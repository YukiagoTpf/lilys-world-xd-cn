"""Reusable Unity 2022.3 SerializedFile & .NET IL reader utilities for Lily's World XD.

Read-only: never writes to or modifies the game installation directory.
"""
from __future__ import annotations

import os
import struct
from collections import defaultdict
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Tuple

import UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator
from UnityPy.helpers.TypeTreeNode import TypeTreeNode
import dnfile

DEFAULT_GAME_DATA_DIR = r"E:\SteamLibrary\steamapps\common\lily's world XD\lily's world XD_Data"
UNITY_VERSION = "2022.3.62f2"

CORE_ASSET_FILES = [
    "globalgamemanagers",
    "globalgamemanagers.assets",
    "resources.assets",
    "level0",
    "level1",
    "level2",
    "level3",
    "level4",
    "level5",
    "sharedassets0.assets",
    "sharedassets1.assets",
    "sharedassets2.assets",
    "sharedassets3.assets",
    "sharedassets4.assets",
    "sharedassets5.assets",
]

# TypeTreeGeneratorAPI emits primitive/string arrays with the element's m_Type
# on the outer node (e.g. m_Type="string" wrapping Array -> string) instead of
# m_Type="vector". UnityPy's C extension caches type enums at TypeTreeNode
# construction time, so we reconstruct the tree with m_Type="vector".
_PRIMITIVE_WRAPPER_TYPES = {
    "string",
    "UInt8",
    "SInt8",
    "char",
    "int",
    "SInt32",
    "UInt32",
    "SInt64",
    "UInt64",
    "SInt16",
    "UInt16",
    "float",
    "double",
    "bool",
    "TypelessData",
}


def rebuild_typetree_node(node: TypeTreeNode) -> TypeTreeNode:
    """Recursively clone a TypeTreeNode, fixing primitive/string array wrapper types."""
    children = [rebuild_typetree_node(ch) for ch in (getattr(node, "m_Children", None) or [])]
    m_type = node.m_Type
    if len(children) == 1 and children[0].m_Type == "Array":
        arr_children = children[0].m_Children or []
        elem_type = arr_children[1].m_Type if len(arr_children) >= 2 else ""
        # Preserve genuine Unity string nodes: string -> Array -> (size, char)
        if not (m_type == "string" and elem_type == "char"):
            if m_type in _PRIMITIVE_WRAPPER_TYPES:
                m_type = "vector"
    return TypeTreeNode(
        m_Level=node.m_Level,
        m_Type=m_type,
        m_Name=node.m_Name,
        m_ByteSize=node.m_ByteSize,
        m_Version=node.m_Version,
        m_Children=children,
        m_TypeFlags=node.m_TypeFlags,
        m_VariableCount=node.m_VariableCount,
        m_Index=node.m_Index,
        m_MetaFlag=node.m_MetaFlag,
        m_RefTypeHash=node.m_RefTypeHash,
    )


class GameAssetContext:
    """Loads core Unity serialized assets with exact Managed DLL TypeTrees."""

    def __init__(self, data_dir: str = DEFAULT_GAME_DATA_DIR, unity_version: str = UNITY_VERSION):
        self.data_dir = os.path.abspath(data_dir)
        self.managed_dir = os.path.join(self.data_dir, "Managed")
        if not os.path.isdir(self.managed_dir):
            raise FileNotFoundError(f"Managed directory not found: {self.managed_dir}")

        self.generator = TypeTreeGenerator(unity_version)
        self.generator.load_local_dll_folder(self.managed_dir)

        self.env = UnityPy.Environment()
        self.loaded_files: List[str] = []
        for rel in CORE_ASSET_FILES:
            path = os.path.join(self.data_dir, rel)
            if os.path.isfile(path):
                self.env.load_file(path)
                self.loaded_files.append(rel)

        self.file_by_basename: Dict[str, Any] = {}
        for k, af in self.env.files.items():
            self.file_by_basename[os.path.basename(k).lower()] = af
            if hasattr(af, "name"):
                self.file_by_basename[os.path.basename(af.name).lower()] = af

        self._tt_cache: Dict[Tuple[str, str], TypeTreeNode] = {}
        self._script_info_cache: Dict[Tuple[str, int, int], Tuple[str, str, str]] = {}
        self._hierarchy_cache: Dict[str, Tuple[Dict[int, str], Dict[int, bool], Dict[int, str]]] = {}

        self.scene_names: Dict[str, str] = self._load_scene_names()
        self.monobehaviours_by_script: Dict[Tuple[str, str, str], List[Any]] = defaultdict(list)
        self._index_monobehaviours()

    def _load_scene_names(self) -> Dict[str, str]:
        names: Dict[str, str] = {}
        for obj in self.env.objects:
            if obj.type.name == "BuildSettings":
                tree = obj.read_typetree()
                for idx, scene_path in enumerate(tree.get("scenes", [])):
                    base = os.path.splitext(os.path.basename(scene_path))[0]
                    names[f"level{idx}"] = base
                break
        return names

    def asset_display_scene(self, asset_file_basename: str) -> str:
        """Map levelN -> Unity scene name (e.g. level2 -> Game); keep non-level names."""
        return self.scene_names.get(asset_file_basename, asset_file_basename)

    def _index_monobehaviours(self) -> None:
        for obj in self.env.objects:
            if obj.type.name != "MonoBehaviour":
                continue
            asm, ns, cn = self.get_script_identity(obj)
            if cn:
                self.monobehaviours_by_script[(asm, ns, cn)].append(obj)

    def get_script_identity(self, obj: Any) -> Tuple[str, str, str]:
        """Return (assembly_name, namespace, class_name) for a MonoBehaviour ObjectReader."""
        raw = obj.get_raw_data()
        if len(raw) < 28:
            return ("", "", "")
        _go_fid, _go_pid, _enabled, sc_fid, sc_pid = struct.unpack_from("<iqB3xiq", raw, 0)
        if sc_pid == 0:
            return ("", "", "")
        af = obj.assets_file
        ck = (af.name, sc_fid, sc_pid)
        cached = self._script_info_cache.get(ck)
        if cached is not None:
            return cached

        target = self._resolve_external_file(af, sc_fid)
        sc_obj = target.objects.get(sc_pid) if target else None
        if sc_obj is not None:
            sc = sc_obj.read()
            info = (
                getattr(sc, "m_AssemblyName", "") or "",
                getattr(sc, "m_Namespace", "") or "",
                getattr(sc, "m_ClassName", "") or "",
            )
        else:
            info = ("", "", "")
        self._script_info_cache[ck] = info
        return info

    def _resolve_external_file(self, assets_file: Any, file_id: int) -> Optional[Any]:
        if file_id == 0:
            return assets_file
        idx = file_id - 1
        if 0 <= idx < len(assets_file.externals):
            ext = assets_file.externals[idx]
            key = os.path.basename(ext.path).lower()
            return self.file_by_basename.get(key)
        return None

    def resolve_pptr(self, assets_file: Any, pptr: Optional[Dict[str, Any]]) -> Optional[Any]:
        if not isinstance(pptr, dict):
            return None
        path_id = pptr.get("m_PathID", 0)
        if not path_id:
            return None
        file_id = pptr.get("m_FileID", 0)
        target = self._resolve_external_file(assets_file, file_id)
        if target is None:
            return None
        return target.objects.get(path_id)

    def get_typetree(self, assembly: str, full_class_name: str) -> TypeTreeNode:
        key = (assembly, full_class_name)
        node = self._tt_cache.get(key)
        if node is None:
            raw_node = self.generator.get_nodes_up(assembly, full_class_name)
            node = rebuild_typetree_node(raw_node)
            self._tt_cache[key] = node
        return node

    def read_mb(self, obj: Any, assembly: str, full_class_name: str) -> Dict[str, Any]:
        nodes = self.get_typetree(assembly, full_class_name)
        return obj.read_typetree(nodes)

    def get_objs(self, assembly: str, namespace: str, class_name: str) -> List[Any]:
        return self.monobehaviours_by_script.get((assembly, namespace, class_name), [])

    def _ensure_hierarchy(self, assets_file: Any) -> Tuple[Dict[int, str], Dict[int, bool], Dict[int, str]]:
        key = os.path.basename(assets_file.name)
        if key in self._hierarchy_cache:
            return self._hierarchy_cache[key]

        go_names: Dict[int, str] = {}
        go_active: Dict[int, bool] = {}
        tf_to_go: Dict[int, int] = {}
        go_to_tf: Dict[int, int] = {}
        tf_parent: Dict[int, int] = {}

        for pid, obj in assets_file.objects.items():
            tn = obj.type.name
            if tn == "GameObject":
                tree = obj.read_typetree()
                go_names[pid] = tree.get("m_Name", "")
                go_active[pid] = bool(tree.get("m_IsActive", True))
            elif tn in ("Transform", "RectTransform"):
                tree = obj.read_typetree()
                go_pid = tree["m_GameObject"]["m_PathID"]
                father_pid = tree["m_Father"]["m_PathID"]
                tf_to_go[pid] = go_pid
                go_to_tf[go_pid] = pid
                tf_parent[pid] = father_pid

        path_cache: Dict[int, str] = {}

        def compute_path(go_pid: int) -> str:
            if go_pid in path_cache:
                return path_cache[go_pid]
            parts: List[str] = []
            seen = set()
            cur = go_pid
            while cur and cur not in seen:
                seen.add(cur)
                parts.append(go_names.get(cur, f"<GO#{cur}>"))
                tf_pid = go_to_tf.get(cur)
                if not tf_pid:
                    break
                parent_tf = tf_parent.get(tf_pid, 0)
                if not parent_tf:
                    break
                cur = tf_to_go.get(parent_tf, 0)
            parts.reverse()
            res = "/".join(parts)
            path_cache[go_pid] = res
            return res

        for go_pid in go_names:
            compute_path(go_pid)

        result = (go_names, go_active, path_cache)
        self._hierarchy_cache[key] = result
        return result

    def get_go_info(self, assets_file: Any, go_path_id: int) -> Tuple[str, str, bool]:
        """Return (go_name, hierarchy_path, is_active) for a GameObject PathID."""
        if not go_path_id:
            return ("", "", True)
        go_names, go_active, path_cache = self._ensure_hierarchy(assets_file)
        return (
            go_names.get(go_path_id, ""),
            path_cache.get(go_path_id, ""),
            go_active.get(go_path_id, True),
        )

    def get_object_name_safe(self, assets_file: Any, pptr: Optional[Dict[str, Any]]) -> str:
        """Read m_Name of a referenced Unity Object (AudioClip, VideoClip, TMP_FontAsset, etc.)."""
        target = self.resolve_pptr(assets_file, pptr)
        if target is None:
            return ""
        try:
            if target.type.name == "MonoBehaviour":
                # Fast header read for MonoBehaviour m_Name without full typetree
                raw = target.get_raw_data()
                if len(raw) >= 32:
                    slen = struct.unpack_from("<I", raw, 28)[0]
                    if slen <= len(raw) - 32:
                        return raw[32 : 32 + slen].decode("utf-8", errors="replace")
                return ""
            d = target.read()
            return getattr(d, "m_Name", "") or ""
        except Exception:
            return ""


# ---------------------------------------------------------------------------
# .NET Assembly-CSharp.dll IL ldstr scanner
# ---------------------------------------------------------------------------

_CIL_OP1_OPERAND_SIZE = {
    0x0E: 1, 0x0F: 1, 0x10: 1, 0x11: 1, 0x12: 1, 0x13: 1, 0x1F: 1,
    0x20: 4, 0x21: 8, 0x22: 4, 0x23: 8,
    0x27: 4, 0x28: 4, 0x29: 4,
    0x2B: 1, 0x2C: 1, 0x2D: 1, 0x2E: 1, 0x2F: 1, 0x30: 1, 0x31: 1,
    0x32: 1, 0x33: 1, 0x34: 1, 0x35: 1, 0x36: 1, 0x37: 1,
    0x38: 4, 0x39: 4, 0x3A: 4, 0x3B: 4, 0x3C: 4, 0x3D: 4, 0x3E: 4,
    0x3F: 4, 0x40: 4, 0x41: 4, 0x42: 4, 0x43: 4, 0x44: 4,
    0x6F: 4, 0x70: 4, 0x71: 4, 0x72: 4, 0x73: 4, 0x74: 4, 0x75: 4,
    0x79: 4, 0x7B: 4, 0x7C: 4, 0x7D: 4, 0x7E: 4, 0x7F: 4, 0x80: 4, 0x81: 4,
    0x8C: 4, 0x8D: 4, 0x8F: 4, 0xA3: 4, 0xA4: 4, 0xA5: 4,
    0xC2: 4, 0xC6: 4, 0xD0: 4, 0xDD: 4, 0xDE: 1,
}

_CIL_OP2_OPERAND_SIZE = {
    0x06: 4, 0x07: 4, 0x09: 2, 0x0A: 2, 0x0B: 2, 0x0C: 2, 0x0D: 2, 0x0E: 2,
    0x12: 1, 0x15: 4, 0x16: 4, 0x1C: 4,
}


@dataclass
class ILStringHit:
    root_class: str
    declaring_type: str
    method_name: str
    il_offset: int
    value: str
    next_calls: List[str] = field(default_factory=list)
    stored_field: str = ""


class AssemblyStringScanner:
    """Accurate ECMA-335 CIL ldstr scanner for Managed .NET assemblies."""

    def __init__(self, dll_path: str):
        self.dll_path = dll_path
        self.pe = dnfile.dnPE(dll_path)
        self.td_rows = self.pe.net.mdtables.TypeDef.rows
        self.md_rows = self.pe.net.mdtables.MethodDef.rows
        self.mr_rows = self.pe.net.mdtables.MemberRef.rows
        self.fd_rows = self.pe.net.mdtables.Field.rows if self.pe.net.mdtables.Field else []

        self.nested_to_enclosing: Dict[int, int] = {}
        if self.pe.net.mdtables.NestedClass:
            for nc in self.pe.net.mdtables.NestedClass.rows:
                self.nested_to_enclosing[nc.NestedClass.row_index] = nc.EnclosingClass.row_index

        self.type_names: Dict[int, str] = {}
        self.method_to_type: Dict[int, str] = {}
        self.field_to_type: Dict[int, str] = {}

        for idx, row in enumerate(self.td_rows, 1):
            tname = self._compute_full_type_name(idx)
            self.type_names[idx] = tname
            for m in row.MethodList:
                self.method_to_type[m.row_index] = tname
            for f in row.FieldList:
                self.field_to_type[f.row_index] = tname

    def _compute_full_type_name(self, td_idx: int) -> str:
        chain: List[Tuple[str, str]] = []
        cur: Optional[int] = td_idx
        seen = set()
        while cur and cur not in seen:
            seen.add(cur)
            row = self.td_rows[cur - 1]
            chain.append((str(row.TypeNamespace or ""), str(row.TypeName or "")))
            cur = self.nested_to_enclosing.get(cur)
        chain.reverse()
        ns0, nm0 = chain[0]
        base = f"{ns0}.{nm0}" if ns0 else nm0
        for _, nm in chain[1:]:
            base += "+" + nm
        return base

    def _get_user_string(self, token: int) -> Optional[str]:
        us = self.pe.net.user_strings
        if not us:
            return None
        offset = token & 0x00FFFFFF
        try:
            item = us.get(offset)
            return item.value if item is not None else None
        except Exception:
            return None

    def _resolve_member_token(self, token: int) -> str:
        table = token >> 24
        rid = token & 0x00FFFFFF
        if table == 0x06 and 1 <= rid <= len(self.md_rows):  # MethodDef
            return f"{self.method_to_type.get(rid, '?')}::{self.md_rows[rid - 1].Name}"
        if table == 0x04 and 1 <= rid <= len(self.fd_rows):  # FieldDef
            return f"{self.field_to_type.get(rid, '?')}::{self.fd_rows[rid - 1].Name}"
        if table == 0x0A and 1 <= rid <= len(self.mr_rows):  # MemberRef
            mr = self.mr_rows[rid - 1]
            cls = mr.Class
            cname = "?"
            if cls and cls.row:
                if hasattr(cls.row, "TypeName"):
                    ns = str(getattr(cls.row, "TypeNamespace", "") or "")
                    tn = str(cls.row.TypeName or "")
                    cname = f"{ns}.{tn}" if ns else tn
                else:
                    cname = type(cls.row).__name__
            return f"{cname}::{mr.Name}"
        return f"tok:{token:#x}"

    def _scan_method_il(self, rva: int) -> List[Tuple[int, str, List[str], str]]:
        if not rva:
            return []
        offset = self.pe.get_offset_from_rva(rva)
        if offset is None:
            return []
        data = self.pe.__data__
        b0 = data[offset]
        fmt = b0 & 0x3
        if fmt == 2:
            code_size = b0 >> 2
            code_start = offset + 1
        elif fmt == 3:
            flags_size, _, code_size, _ = struct.unpack_from("<HHII", data, offset)
            code_start = offset + (flags_size >> 12) * 4
        else:
            return []

        code = data[code_start : code_start + code_size]
        instrs: List[Tuple[int, int, Optional[int]]] = []
        i, n = 0, len(code)
        while i < n:
            il_off = i
            op = code[i]
            i += 1
            if op == 0x45:  # switch
                if i + 4 > n:
                    break
                cnt = struct.unpack_from("<I", code, i)[0]
                i += 4 + cnt * 4
                instrs.append((il_off, op, None))
            elif op == 0xFE:
                if i >= n:
                    break
                op2 = code[i]
                i += 1
                sz = _CIL_OP2_OPERAND_SIZE.get(op2, 0)
                i += sz
                instrs.append((il_off, 0xFE00 | op2, None))
            else:
                sz = _CIL_OP1_OPERAND_SIZE.get(op, 0)
                val = None
                if sz == 4 and i + 4 <= n:
                    val = struct.unpack_from("<I", code, i)[0]
                i += sz
                instrs.append((il_off, op, val))

        hits: List[Tuple[int, str, List[str], str]] = []
        for idx, (il_off, op, val) in enumerate(instrs):
            if op != 0x72 or val is None or (val >> 24) != 0x70:
                continue
            s = self._get_user_string(val)
            if s is None:
                continue
            next_calls: List[str] = []
            stored_field = ""
            for j in range(idx + 1, min(len(instrs), idx + 18)):
                _, op2, val2 = instrs[j]
                if op2 in (0x7D, 0x80) and val2 and not stored_field and j <= idx + 3:  # stfld / stsfld
                    stored_field = self._resolve_member_token(val2)
                if op2 in (0x28, 0x6F, 0x73) and val2:  # call / callvirt / newobj
                    next_calls.append(self._resolve_member_token(val2))
                    if len(next_calls) >= 3:
                        break
            hits.append((il_off, s, next_calls, stored_field))
        return hits

    def scan_all(self, include_root_classes: Optional[set] = None) -> List[ILStringHit]:
        hits: List[ILStringHit] = []
        for idx, row in enumerate(self.td_rows, 1):
            decl = self.type_names[idx]
            root = decl.split("+")[0]
            if include_root_classes is not None and root not in include_root_classes:
                continue
            for m in row.MethodList:
                rva = m.row.Rva
                if not rva:
                    continue
                mname = str(m.row.Name or "")
                for il_off, val, calls, sfield in self._scan_method_il(rva):
                    hits.append(
                        ILStringHit(
                            root_class=root,
                            declaring_type=decl,
                            method_name=mname,
                            il_offset=il_off,
                            value=val,
                            next_calls=calls,
                            stored_field=sfield,
                        )
                    )
        return hits


# ---------------------------------------------------------------------------
# Yarn Spinner v2 compiledYarnProgram protobuf RUN_COMMAND parser
# ---------------------------------------------------------------------------

def _pb_read_varint(buf: bytes, i: int) -> Tuple[int, int]:
    val = 0
    shift = 0
    n = len(buf)
    while i < n:
        b = buf[i]
        i += 1
        val |= (b & 0x7F) << shift
        if not (b & 0x80):
            return val, i
        shift += 7
        if shift > 63:
            break
    return val, i


def _pb_iter_fields(buf: bytes):
    i = 0
    n = len(buf)
    while i < n:
        tag, i = _pb_read_varint(buf, i)
        fnum = tag >> 3
        wt = tag & 0x7
        if wt == 0:
            val, i = _pb_read_varint(buf, i)
            yield fnum, wt, val
        elif wt == 1:
            yield fnum, wt, buf[i : i + 8]
            i += 8
        elif wt == 5:
            yield fnum, wt, buf[i : i + 4]
            i += 4
        elif wt == 2:
            ln, i = _pb_read_varint(buf, i)
            yield fnum, wt, buf[i : i + ln]
            i += ln
        else:
            break


def parse_yarn_program_commands(prog_bytes: bytes) -> List[Tuple[str, str]]:
    """Extract all (node_name, command_text) pairs from Yarn Spinner v2 Program protobuf."""
    cmds: List[Tuple[str, str]] = []
    if not prog_bytes:
        return cmds
    for fn, wt, val in _pb_iter_fields(prog_bytes):
        if fn != 2 or wt != 2:  # Program.nodes map<string, Node>
            continue
        node_name = ""
        node_buf = b""
        for k, w2, v2 in _pb_iter_fields(val):
            if k == 1 and w2 == 2:
                node_name = v2.decode("utf-8", errors="replace")
            elif k == 2 and w2 == 2:
                node_buf = v2
        for k, w2, v2 in _pb_iter_fields(node_buf):
            if k != 2 or w2 != 2:  # Node.instructions
                continue
            opcode = 0
            str_operands: List[str] = []
            for k3, w3, v3 in _pb_iter_fields(v2):
                if k3 == 1 and w3 == 0:
                    opcode = v3
                elif k3 == 2 and w3 == 2:  # Operand
                    for k4, w4, v4 in _pb_iter_fields(v3):
                        if k4 == 1 and w4 == 2:
                            str_operands.append(v4.decode("utf-8", errors="replace"))
            # Yarn.Instruction.OpCode.RUN_COMMAND == 3
            if opcode == 3 and str_operands:
                cmds.append((node_name, str_operands[0]))
    return cmds


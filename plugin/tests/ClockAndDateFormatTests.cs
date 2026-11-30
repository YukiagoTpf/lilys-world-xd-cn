using System;
using System.Globalization;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    /// <summary>
    /// 验证 RB-04 任务栏 12 小时制时钟中文化与 RB-05 动态日期格式中文化纯逻辑。
    /// </summary>
    public sealed class ClockAndDateFormatTests
    {
        [Theory]
        [InlineData("3:42 PM", "下午 3:42")]
        [InlineData("12:00 AM", "上午 12:00")]
        [InlineData("12:00 PM", "下午 12:00")]
        [InlineData("1:05 AM", "上午 1:05")]
        [InlineData("09:30 PM", "下午 09:30")]
        [InlineData("8:15:09 AM", "上午 8:15:09")]
        [InlineData("11:59:59 PM", "下午 11:59:59")]
        [InlineData("7:08 pm", "下午 7:08")]
        [InlineData("  4:20 AM  ", "上午 4:20")]
        public void TryFormatChineseClock_ConvertsValid12HourClockStrings(string input, string expected)
        {
            Assert.True(ClockAndDateFormatHelper.TryFormatChineseClock(input, out string formatted));
            Assert.Equal(expected, formatted);

            // 幂等短路：已转换为中文的输出再次传入必须返回 false（O(1) 无闪烁）
            Assert.False(ClockAndDateFormatHelper.TryFormatChineseClock(formatted, out _));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("下午 3:42")]
        [InlineData("上午 12:05:09")]
        [InlineData("14:30")]
        [InlineData("23:59:59")]
        [InlineData("Meet at 3:00 PM")]
        [InlineData("0:30 AM")]
        [InlineData("13:00 PM")]
        [InlineData("8:60 PM")]
        [InlineData("8:15:60 AM")]
        [InlineData("123:45 PM")]
        [InlineData("AM")]
        [InlineData("PM")]
        public void TryFormatChineseClock_ShortCircuitsAndRejectsNonClockOrAlreadyLocalizedInputs(string input)
        {
            Assert.False(ClockAndDateFormatHelper.TryFormatChineseClock(input, out string formatted));
            Assert.Null(formatted);
        }

        [Theory]
        [InlineData("MMMM d, yyyy", "yyyy'年'M'月'd'日'", "2026年11月30日")]
        [InlineData("MMM d, yyyy", "yyyy'年'M'月'd'日'", "2026年11月30日")]
        [InlineData("MMMM dd, yyyy", "yyyy'年'M'月'd'日'", "2026年11月30日")]
        [InlineData("d MMMM yyyy", "yyyy'年'M'月'd'日'", "2026年11月30日")]
        [InlineData("dddd, MMMM d, yyyy", "yyyy'年'M'月'd'日'", "2026年11月30日")]
        [InlineData("MMMM d", "M'月'd'日'", "11月30日")]
        [InlineData("MMMM yyyy", "yyyy'年'M'月'", "2026年11月")]
        [InlineData("MMMM", "M'月'", "11月")]
        public void TryLocalizeDateFormat_ConvertsEnglishNaturalLanguageDateFormats(
            string inputFormat,
            string expectedFormat,
            string expectedFormattedDate)
        {
            Assert.True(ClockAndDateFormatHelper.TryLocalizeDateFormat(inputFormat, out string localized));
            Assert.Equal(expectedFormat, localized);

            // 幂等性：再次传入中文格式必须返回 false
            Assert.False(ClockAndDateFormatHelper.TryLocalizeDateFormat(localized, out _));

            // 跨区域文化一致性：无论英文系统还是中文系统均输出干净中文日期，无英文月份或中英混排
            var sampleDate = new DateTime(2026, 11, 30);
            Assert.Equal(expectedFormattedDate, sampleDate.ToString(localized, CultureInfo.InvariantCulture));
            Assert.Equal(expectedFormattedDate, sampleDate.ToString(localized, CultureInfo.GetCultureInfo("en-US")));
            Assert.Equal(expectedFormattedDate, sampleDate.ToString(localized, CultureInfo.GetCultureInfo("zh-CN")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("MM/dd/yyyy")]
        [InlineData("M/d/yyyy")]
        [InlineData("yyyyMMdd")]
        [InlineData("ddMMyyyy")]
        [InlineData("yyyy-MM-dd")]
        [InlineData("HH:mm:ss")]
        [InlineData("yyyy'年'M'月'd'日'")]
        [InlineData("'MMM' MM/dd/yyyy")]
        [InlineData("\"MMMM\" yyyy-MM-dd")]
        public void TryLocalizeDateFormat_PreservesNumericCompactPasswordAndAlreadyChineseFormats(string inputFormat)
        {
            Assert.False(ClockAndDateFormatHelper.TryLocalizeDateFormat(inputFormat, out string localized));
            Assert.Null(localized);
        }
    }
}

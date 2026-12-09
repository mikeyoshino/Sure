using System.Globalization;
using System.Text.RegularExpressions;

namespace Sure.Mobile.Core
{
    public static class MoneyAmount
    {
        private const string AmountPattern = @"\A(?:[0-9]+|[1-9][0-9]{0,2}(?:,[0-9]{3})+)(?:\.[0-9]{1,2})?\z";

        public static long ParseMinor(string text)
        {
            string value = text.Trim();
            if (!Regex.IsMatch(value, AmountPattern) ||
                !decimal.TryParse(value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out decimal amount) ||
                amount <= 0 ||
                amount > long.MaxValue / 100m ||
                decimal.Truncate(amount * 100m) != amount * 100m)
            {
                throw new FormatException("กรุณากรอกจำนวนเงินมากกว่าศูนย์ ทศนิยมไม่เกิน 2 ตำแหน่ง");
            }

            return decimal.ToInt64(amount * 100m);
        }

        public static long ParseNonNegativeMinor(string text)
        {
            string value = text.Trim();
            if (Regex.IsMatch(value, AmountPattern) &&
                decimal.TryParse(value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal amount) && amount == 0m)
            {
                return 0;
            }

            return ParseMinor(text);
        }

        public static string FormatBaht(long minor)
        {
            return (minor / 100m).ToString("N2", CultureInfo.InvariantCulture);
        }
    }
}

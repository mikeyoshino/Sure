using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Games
{
    internal static partial class GameName
    {
        public const int MaxLength = 100;

        public static (string Display, string Key) ForCreation(string name)
        {
            string display = NormalizeDisplay(name, ApiErrorCode.GameNameInvalid);
            bool visible = false;
            foreach (Rune scalar in display.EnumerateRunes())
            {
                if (scalar.Value != ' ' && !CatalogUnicode.IsFormat(scalar.Value))
                {
                    visible = true;
                    break;
                }
            }

            if (!visible || display.Contains('<') || display.Contains('>') || UrlPattern().IsMatch(display))
            {
                throw new BusinessException(ApiErrorCode.GameNameInvalid);
            }

            return (display, CatalogUnicode.FullCaseFold(display));
        }

        public static string ForSearch(string? query)
        {
            return CatalogUnicode.FullCaseFold(
                NormalizeDisplay(query ?? string.Empty, ApiErrorCode.RequestValidationFailed));
        }

        private static string NormalizeDisplay(string value, ApiErrorCode error)
        {
            ReadOnlySpan<char> remaining = value.AsSpan();
            while (!remaining.IsEmpty)
            {
                if (Rune.DecodeFromUtf16(remaining, out _, out int consumed) != OperationStatus.Done)
                {
                    throw new BusinessException(error);
                }

                remaining = remaining[consumed..];
            }

            string normalized = CatalogUnicode.NormalizeNfkc(value);
            StringBuilder result = new StringBuilder();
            bool pendingSpace = false;
            int length = 0;
            foreach (Rune scalar in normalized.EnumerateRunes())
            {
                if (CatalogUnicode.IsWhitespace(scalar.Value))
                {
                    pendingSpace = length > 0;
                    continue;
                }

                if (CatalogUnicode.IsControl(scalar.Value))
                {
                    throw new BusinessException(error);
                }

                if (pendingSpace)
                {
                    result.Append(' ');
                    length++;
                    pendingSpace = false;
                }

                length++;
                if (length > MaxLength)
                {
                    throw new BusinessException(error);
                }

                result.Append(scalar.ToString());
            }

            return result.ToString();
        }

        [GeneratedRegex(@"(?:[a-z][a-z0-9+.-]*:[/\\]|(?:^|[\s(])[/\\]{2}\S|(?:^|[\s(])www\.|(?:^|[\s(])(?:https?|ftp|mailto|data|javascript|file|steam|magnet):\S)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
        private static partial Regex UrlPattern();
    }
}

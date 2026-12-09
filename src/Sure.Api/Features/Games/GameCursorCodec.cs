using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Games
{
    internal sealed class GameCursor
    {
        public string Query { get; }
        public string NameKey { get; }
        public Guid Id { get; }

        public GameCursor(string query, string nameKey, Guid id)
        {
            Query = query;
            NameKey = nameKey;
            Id = id;
        }
    }

    internal sealed class GameCursorCodec
    {
        private readonly IDataProtector _protector;

        public GameCursorCodec(IDataProtectionProvider provider)
        {
            _protector = provider.CreateProtector("Sure.GameCatalog.Unicode15.0.NormalizedName-Id.Asc.v1");
        }

        public string Encode(string query, string normalizedName, Guid id)
        {
            return _protector.Protect(JsonSerializer.Serialize(new GameCursor(query, normalizedName, id)));
        }

        public GameCursor Decode(string value, string query)
        {
            if (value.Length == 0 || value.Length > 8192)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            try
            {
                GameCursor? cursor = JsonSerializer.Deserialize<GameCursor>(_protector.Unprotect(value));
                if (cursor == null || cursor.Query != query || string.IsNullOrEmpty(cursor.NameKey) || cursor.Id == Guid.Empty)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }

                return cursor;
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }
        }
    }
}

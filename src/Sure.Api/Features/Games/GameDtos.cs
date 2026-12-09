using System.ComponentModel.DataAnnotations;

namespace Sure.Api.Features.Games
{
    public sealed class GameQuery
    {
        public string? Q { get; set; }

        [DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? Cursor { get; set; }

        [DisplayFormat(ConvertEmptyStringToNull = false)]
        public string? Limit { get; set; }
    }

    public sealed class CreateGameRequest
    {
        // Empty names reach the business validator; missing/null names are invalid JSON shape.
        [Required(AllowEmptyStrings = true)]
        public string Name { get; init; } = null!;
    }

    public sealed class GameResponse
    {
        public Guid Id { get; }
        public string Name { get; }

        public GameResponse(Guid id, string name)
        {
            Id = id;
            Name = name;
        }
    }

    public sealed class GameListResponse
    {
        public GameResponse[] Items { get; }
        public string? NextCursor { get; }

        public GameListResponse(GameResponse[] items, string? nextCursor)
        {
            Items = items;
            NextCursor = nextCursor;
        }
    }
}

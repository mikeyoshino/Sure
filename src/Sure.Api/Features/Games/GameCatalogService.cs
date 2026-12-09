using System.Data;
using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;
using Sure.Api.Persistence;

namespace Sure.Api.Features.Games
{
    public interface IGameCatalogService
    {
        Task<GameListResponse> ListAsync(
            ClaimsPrincipal principal, GameQuery query, CancellationToken cancellationToken);

        Task<(GameResponse Game, bool Created)> CreateAsync(
            ClaimsPrincipal principal, CreateGameRequest request, CancellationToken cancellationToken);
    }

    internal sealed class GameCatalogService : IGameCatalogService
    {
        private static readonly TimeSpan CreationWindow = TimeSpan.FromHours(1);
        private readonly SureDbContext _database;
        private readonly ICurrentMemberService _members;
        private readonly GameCursorCodec _cursors;
        private readonly GameCatalogLimits _limits;
        private readonly TimeProvider _clock;

        public GameCatalogService(SureDbContext database, ICurrentMemberService members,
            GameCursorCodec cursors, GameCatalogLimits limits, TimeProvider clock)
        {
            _database = database;
            _members = members;
            _cursors = cursors;
            _limits = limits;
            _clock = clock;
        }

        public async Task<GameListResponse> ListAsync(
            ClaimsPrincipal principal, GameQuery query, CancellationToken cancellationToken)
        {
            await _members.GetRequiredAsync(principal, cancellationToken);
            int limit = 20;
            if (query.Limit != null &&
                (!int.TryParse(query.Limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) ||
                    limit < 1 || limit > 30))
            {
                throw new BusinessException(ApiErrorCode.RequestValidationFailed);
            }

            string key = GameName.ForSearch(query.Q);
            IQueryable<Game> rows = _database.Games.AsNoTracking().Where(game => game.Status == "active");
            if (key.Length > 0)
            {
                rows = rows.Where(game => game.NormalizedName.Contains(key));
            }

            if (query.Cursor != null)
            {
                GameCursor cursor = _cursors.Decode(query.Cursor, key);
                rows = rows.Where(game => EF.Functions.GreaterThan(
                    ValueTuple.Create(game.NormalizedName, game.Id), ValueTuple.Create(cursor.NameKey, cursor.Id)));
            }

            var page = await rows.OrderBy(game => game.NormalizedName).ThenBy(game => game.Id)
                .Select(game => new { game.Id, game.Name, game.NormalizedName })
                .Take(limit + 1).ToListAsync(cancellationToken);
            string? nextCursor = null;
            if (page.Count > limit)
            {
                nextCursor = _cursors.Encode(key, page[limit - 1].NormalizedName, page[limit - 1].Id);
                page.RemoveAt(limit);
            }

            return new GameListResponse(page.ConvertAll(game =>
            {
                return new GameResponse(game.Id, game.Name);
            }).ToArray(), nextCursor);
        }

        public async Task<(GameResponse Game, bool Created)> CreateAsync(
            ClaimsPrincipal principal, CreateGameRequest request, CancellationToken cancellationToken)
        {
            CurrentMemberIdentity member = await _members.GetRequiredAsync(principal, cancellationToken);
            (string display, string key) = GameName.ForCreation(request.Name);

            Game? existing = await FindAsync(key, cancellationToken);
            if (existing != null)
            {
                return (ExistingGame(existing), false);
            }

            await using var transaction = await _database.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            // Serialize new names of one member across hosts, without blocking FK key-share reads.
            List<string> status = await _database.Database.SqlQuery<string>(
                $"""SELECT account_status AS "Value" FROM users WHERE id = {member.Id} FOR NO KEY UPDATE""")
                .ToListAsync(cancellationToken);
            if (status.Count == 0)
            {
                throw new BusinessException(ApiErrorCode.AuthenticationRequired);
            }

            if (status[0] != "active")
            {
                throw new BusinessException(ApiErrorCode.AccountUnavailable);
            }

            Guid id = Guid.NewGuid();
            DateTimeOffset now = _clock.GetUtcNow();
            int inserted = await _database.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO games (id, name, normalized_name, status, created_by, created_at)
                VALUES ({id}, {display}, {key}, 'active', {member.Id}, {now})
                ON CONFLICT (normalized_name) DO NOTHING
                """, cancellationToken);

            if (inserted == 0)
            {
                existing = await FindAsync(key, cancellationToken);
                if (existing == null)
                {
                    throw new InvalidOperationException("The catalog conflict row disappeared.");
                }

                return (ExistingGame(existing), false);
            }

            // Count this candidate only if it can commit. A duplicate never consumes creation quota.
            DateTimeOffset cutoff = now - CreationWindow;
            List<DateTimeOffset> excess = await _database.Games
                .Where(game => game.CreatedBy == member.Id && game.CreatedAt > cutoff)
                .OrderByDescending(game => game.CreatedAt).Skip(_limits.CreationsPerMemberPerHour)
                .Select(game => game.CreatedAt).Take(1).ToListAsync(cancellationToken);
            if (excess.Count != 0)
            {
                throw new BusinessException(ApiErrorCode.RateLimitExceeded, excess[0] + CreationWindow - now);
            }

            await transaction.CommitAsync(cancellationToken);
            return (new GameResponse(id, display), true);
        }

        private async Task<Game?> FindAsync(string key, CancellationToken cancellationToken)
        {
            return await _database.Games.AsNoTracking().SingleOrDefaultAsync(
                game => game.NormalizedName == key, cancellationToken);
        }

        private static GameResponse ExistingGame(Game game)
        {
            if (game.Status != "active")
            {
                throw new BusinessException(ApiErrorCode.GameUnavailable);
            }

            return new GameResponse(game.Id, game.Name);
        }
    }
}

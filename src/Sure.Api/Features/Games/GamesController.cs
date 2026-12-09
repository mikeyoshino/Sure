using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Games
{
    [ApiController]
    [Authorize]
    [GameCatalogEndpoint]
    [Route("api/v1/games")]
    public sealed class GamesController : ControllerBase
    {
        private readonly IGameCatalogService _games;
        private readonly ILogger<GamesController> _logger;

        public GamesController(IGameCatalogService games, ILogger<GamesController> logger)
        {
            _games = games;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> ListAsync([FromQuery] GameQuery query, CancellationToken cancellationToken)
        {
            try
            {
                GameListResponse games = await _games.ListAsync(User, query, cancellationToken);
                return Ok(new ApiSuccessResponse<GameListResponse>(games));
            }
            catch (BusinessException ex)
            {
                return Failure(ex);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read the game catalog.");
                throw new RequestProcessingException("Failed to read the game catalog.", ex);
            }
        }

        [HttpPost]
        [RequestSizeLimit(16384)]
        public async Task<IActionResult> CreateAsync(
            [FromBody] CreateGameRequest request, CancellationToken cancellationToken)
        {
            try
            {
                (GameResponse game, bool created) = await _games.CreateAsync(User, request, cancellationToken);
                if (created)
                {
                    return StatusCode(StatusCodes.Status201Created, new ApiSuccessResponse<GameResponse>(game));
                }

                return Ok(new ApiSuccessResponse<GameResponse>(game));
            }
            catch (BusinessException ex)
            {
                return Failure(ex);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to add a game to the catalog.");
                throw new RequestProcessingException("Failed to add a game to the catalog.", ex);
            }
        }

        private IActionResult Failure(BusinessException exception)
        {
            if (exception.RetryAfter.HasValue)
            {
                Response.Headers.RetryAfter = Math.Ceiling(exception.RetryAfter.Value.TotalSeconds)
                    .ToString(CultureInfo.InvariantCulture);
            }

            return StatusCode(BusinessErrorHttpStatus.Get(exception.Code), new ApiFailureResponse(exception.Code));
        }
    }
}

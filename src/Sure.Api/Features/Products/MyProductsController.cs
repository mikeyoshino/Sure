using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Sure.Api.Features.Products
{
    [ApiController]
    [Authorize]
    [Route("api/v1/me/products")]
    public sealed class MyProductsController : ProductApiControllerBase
    {
        private readonly IProductService _service;
        private readonly ILogger<MyProductsController> _logger;

        public MyProductsController(IProductService service, ILogger<MyProductsController> logger)
        {
            _service = service;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> ListAsync(
            [FromQuery] string? status,
            [FromQuery] string? productType,
            [FromQuery] int? limit,
            [FromQuery] string? cursor,
            CancellationToken cancellationToken)
        {
            return await RespondAsync(async () =>
            {
                return await _service.ListAsync(
                    CurrentMemberId(), status, limit, cursor, cancellationToken, productType);
            }, StatusCodes.Status200OK, _logger, "list", cancellationToken);
        }
    }
}

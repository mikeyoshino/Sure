using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Features.Orders
{
    [ApiController]
    [Authorize]
    [Route("api/v1/orders")]
    public sealed class OrdersController : ControllerBase
    {
        private readonly IOrderService _orders;
        private readonly ILogger<OrdersController> _logger;

        public OrdersController(IOrderService orders, ILogger<OrdersController> logger)
        {
            _orders = orders;
            _logger = logger;
        }

        [HttpPost]
        public async Task<IActionResult> CreateAsync(
            [FromBody] CreateOrderRequest request, CancellationToken cancellationToken)
        {
            try
            {
                Guid memberId = CurrentMember.GetId(User);
                CreateOrderResult result = await _orders.CreateAsync(memberId, request, cancellationToken);
                ApiSuccessResponse<OrderResponse> response =
                    new ApiSuccessResponse<OrderResponse>(result.Order);
                if (result.Created)
                {
                    return StatusCode(StatusCodes.Status201Created, response);
                }

                return Ok(response);
            }
            catch (BusinessException ex)
            {
                return StatusCode(BusinessErrorHttpStatus.Get(ex.Code), new ApiFailureResponse(ex.Code));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create order.");
                throw new RequestProcessingException("Failed to create order.", ex);
            }
        }

        [HttpGet("{orderId:guid}")]
        public async Task<IActionResult> GetByIdAsync(
            [FromRoute] Guid orderId, CancellationToken cancellationToken)
        {
            try
            {
                Guid memberId = CurrentMember.GetId(User);
                DateTimeOffset? authenticatedAt = CurrentMember.GetAuthenticatedAt(User);
                OrderResponse result = await _orders.GetByIdWithAuthenticationAsync(
                    memberId, orderId, authenticatedAt, cancellationToken);
                return Ok(new ApiSuccessResponse<OrderResponse>(result));
            }
            catch (BusinessException ex)
            {
                return StatusCode(BusinessErrorHttpStatus.Get(ex.Code), new ApiFailureResponse(ex.Code));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read order {OrderId}.", orderId);
                throw new RequestProcessingException("Failed to read order.", ex);
            }
        }
    }

    [ApiController]
    [Authorize]
    [Route("api/v1/me/orders")]
    public sealed class MyOrdersController : ControllerBase
    {
        private readonly IOrderService _orders;
        private readonly ILogger<MyOrdersController> _logger;

        public MyOrdersController(IOrderService orders, ILogger<MyOrdersController> logger)
        {
            _orders = orders;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> ListAsync(
            [FromQuery] string? role, [FromQuery] string? status,
            [FromQuery] int? limit, [FromQuery] string? cursor,
            CancellationToken cancellationToken,
            [FromQuery] string? productType = null,
            [FromQuery] string? deliveryStatus = null)
        {
            try
            {
                Guid memberId = CurrentMember.GetId(User);
                if (Request.Query["role"].Count > 1 ||
                    Request.Query["productType"].Count > 1 ||
                    Request.Query["deliveryStatus"].Count > 1)
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
                OrderListResponse result;
                if (productType == null && deliveryStatus == null)
                {
                    result = await _orders.ListAsync(
                        memberId, role ?? "", status, limit, cursor, cancellationToken);
                }
                else
                {
                    result = await _orders.ListFilteredAsync(memberId, role ?? "", status,
                        productType, deliveryStatus, limit, cursor, cancellationToken);
                }
                return Ok(new ApiSuccessResponse<OrderListResponse>(result));
            }
            catch (BusinessException ex)
            {
                return StatusCode(BusinessErrorHttpStatus.Get(ex.Code), new ApiFailureResponse(ex.Code));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to list current member orders.");
                throw new RequestProcessingException("Failed to list orders.", ex);
            }
        }
    }
}

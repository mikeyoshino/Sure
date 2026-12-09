using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Auth;

namespace Sure.Api.Features.Members
{
    [ApiController]
    [Authorize]
    [Route("api/v1/me")]
    public sealed class MembersController : ControllerBase
    {
        private readonly IMemberReadService _members;
        private readonly ILogger<MembersController> _logger;

        public MembersController(IMemberReadService members, ILogger<MembersController> logger)
        {
            _members = members;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> GetMeAsync(CancellationToken cancellationToken)
        {
            try
            {
                Guid memberId = CurrentMember.GetId(User);
                MemberResponse result = await _members.GetMemberAsync(memberId, cancellationToken);
                return Ok(new ApiSuccessResponse<MemberResponse>(result));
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
                _logger.LogError(ex, "Failed to read current member.");
                throw new RequestProcessingException("Failed to read current member.", ex);
            }
        }

        [HttpGet("dashboard")]
        public async Task<IActionResult> GetDashboardAsync(
            CancellationToken cancellationToken, [FromQuery] string? role = null)
        {
            try
            {
                Guid memberId = CurrentMember.GetId(User);
                if (Request.Query["role"].Count > 1 || role != null &&
                    role != "seller" && role != "buyer")
                {
                    throw new BusinessException(ApiErrorCode.RequestValidationFailed);
                }
                if (role == "buyer")
                {
                    BuyerDashboardResponse buyer = await _members.GetBuyerDashboardAsync(
                        memberId, cancellationToken);
                    return Ok(new ApiSuccessResponse<BuyerDashboardResponse>(buyer));
                }
                DashboardResponse result = await _members.GetDashboardAsync(memberId, cancellationToken);
                return Ok(new ApiSuccessResponse<DashboardResponse>(result));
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
                _logger.LogError(ex, "Failed to read current member dashboard.");
                throw new RequestProcessingException("Failed to read current member dashboard.", ex);
            }
        }
    }
}

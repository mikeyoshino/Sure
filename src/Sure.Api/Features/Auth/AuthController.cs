using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sure.Api.Contracts;
using Sure.Api.Features.Members;

namespace Sure.Api.Features.Auth
{
    [ApiController]
    [AllowAnonymous]
    [Route("api/v1/auth")]
    public sealed class AuthController : ControllerBase
    {
        private readonly ILogger<AuthController> _logger;
        private readonly IAuthFlowService _authFlow;
        private readonly IMemberSessionService _sessions;

        public AuthController(
            IAuthFlowService authFlow,
            IMemberSessionService sessions,
            ILogger<AuthController> logger)
        {
            _authFlow = authFlow;
            _sessions = sessions;
            _logger = logger;
        }

        [HttpPost("otp/requests")]
        public async Task<IActionResult> RequestOtpAsync(
            [FromBody] OtpRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                OtpChallengeResponse data = await _authFlow.RequestOtpAsync(
                    request, cancellationToken);
                return Ok(new ApiSuccessResponse<OtpChallengeResponse>(data));
            }
            catch (BusinessException ex)
            {
                return BusinessFailure(ex);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to request OTP.");
                throw new RequestProcessingException("Failed to request OTP.", ex);
            }
        }

        [HttpPost("otp/verifications")]
        public async Task<IActionResult> VerifyOtpAsync(
            [FromBody] OtpVerificationRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                AuthResultResponse data = await _authFlow.VerifyOtpAsync(
                    request, cancellationToken);
                if (data.NextStep == "ready")
                {
                    if (data.Member == null || data.RegistrationToken != null ||
                        data.RegistrationExpiresAt.HasValue ||
                        data.Member.AccountStatus != "active")
                    {
                        throw new InvalidOperationException("Auth flow returned an invalid state.");
                    }

                    await _sessions.SignInAsync(
                        HttpContext, data.Member.Id, cancellationToken);
                }
                else if (data.NextStep != "complete_profile" ||
                    data.Member != null ||
                    string.IsNullOrWhiteSpace(data.RegistrationToken) ||
                    !data.RegistrationExpiresAt.HasValue)
                {
                    throw new InvalidOperationException("Auth flow returned an invalid state.");
                }

                return Ok(new ApiSuccessResponse<AuthResultResponse>(data));
            }
            catch (BusinessException ex)
            {
                return BusinessFailure(ex);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to verify OTP.");
                throw new RequestProcessingException("Failed to verify OTP.", ex);
            }
        }

        [HttpPost("registration")]
        public async Task<IActionResult> RegisterAsync(
            [FromBody] RegistrationRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                RegistrationResult registration = await _authFlow.RegisterAsync(
                    request, cancellationToken);
                MemberResponse data = registration.Member;
                if (data.AccountStatus != "active")
                {
                    throw new InvalidOperationException(
                        "A non-active member cannot receive a session.");
                }

                await _sessions.SignInAsync(
                    HttpContext, data.Id, cancellationToken);
                if (registration.Created)
                {
                    return StatusCode(
                        StatusCodes.Status201Created,
                        new ApiSuccessResponse<MemberResponse>(data));
                }

                return Ok(new ApiSuccessResponse<MemberResponse>(data));
            }
            catch (BusinessException ex)
            {
                return BusinessFailure(ex);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to register member.");
                throw new RequestProcessingException("Failed to register member.", ex);
            }
        }

        [HttpPost("logout")]
        public async Task<IActionResult> LogoutAsync(
            [FromBody] LogoutRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                if (User.Identity?.IsAuthenticated == true)
                {
                    await _sessions.RevokeAsync(HttpContext, cancellationToken);
                }

                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Ok(new ApiSuccessResponse<LogoutResponse>(new LogoutResponse()));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to revoke the current session.");
                throw new RequestProcessingException("Failed to revoke the current session.", ex);
            }
        }

        private IActionResult BusinessFailure(BusinessException exception)
        {
            if (exception.RetryAfter.HasValue)
            {
                long seconds = (long)Math.Ceiling(
                    exception.RetryAfter.Value.TotalSeconds);
                Response.Headers.RetryAfter =
                    seconds.ToString(CultureInfo.InvariantCulture);
            }

            return StatusCode(
                BusinessErrorHttpStatus.Get(exception.Code),
                new ApiFailureResponse(exception.Code));
        }
    }

    public sealed class LogoutRequest
    {
    }

    public sealed class LogoutResponse
    {
    }
}

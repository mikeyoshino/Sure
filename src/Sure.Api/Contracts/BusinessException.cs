namespace Sure.Api.Contracts
{
    public sealed class BusinessException : Exception
    {
        public ApiErrorCode Code { get; }
        public TimeSpan? RetryAfter { get; }

        public BusinessException(
            ApiErrorCode code,
            TimeSpan? retryAfter = null)
            : base(code.ToString())
        {
            if (code == ApiErrorCode.UnexpectedSystemError)
            {
                throw new ArgumentException(
                    "System errors require the original exception.",
                    nameof(code));
            }

            int status = BusinessErrorHttpStatus.Get(code);

            if (status == 429 && !retryAfter.HasValue)
            {
                throw new ArgumentException(
                    "A rate-limited response requires a retry delay.",
                    nameof(retryAfter));
            }

            if (status != 429 && retryAfter.HasValue)
            {
                throw new ArgumentException(
                    "Only rate-limited responses may have a retry delay.",
                    nameof(retryAfter));
            }

            if (retryAfter.HasValue && retryAfter.Value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(retryAfter));
            }

            Code = code;
            RetryAfter = retryAfter;
        }
    }
}

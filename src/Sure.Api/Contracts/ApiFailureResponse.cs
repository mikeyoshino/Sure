namespace Sure.Api.Contracts
{
    public sealed class ApiFailureResponse
    {
        public bool Success { get; }
        public int Code { get; }

        public ApiFailureResponse(ApiErrorCode code)
        {
            Success = false;
            Code = (int)code;
        }
    }
}

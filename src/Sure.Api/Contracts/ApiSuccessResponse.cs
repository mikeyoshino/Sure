namespace Sure.Api.Contracts
{
    public sealed class ApiSuccessResponse<T> where T : class
    {
        public bool Success { get; }
        public T Data { get; }

        public ApiSuccessResponse(T data)
        {
            ArgumentNullException.ThrowIfNull(data);

            Success = true;
            Data = data;
        }
    }
}

namespace Sure.Api.Contracts
{
    public sealed class RequestProcessingException : Exception
    {
        public RequestProcessingException(
            string message,
            Exception innerException)
            : base(message, innerException)
        {
        }
    }
}

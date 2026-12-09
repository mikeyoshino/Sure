namespace Sure.Mobile.Core
{
    public enum PolicyKind
    {
        Terms,
        Privacy,
        DealTerms
    }

    public sealed class PolicyTextResponse
    {
        public string Version { get; }
        public string Text { get; }

        public PolicyTextResponse(string version, string text)
        {
            Version = version;
            Text = text;
        }
    }
}

using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Sure.Api.Features.Products
{
    public sealed class PhotoUploadRequest
    {
        [BindRequired]
        public IFormFile File { get; set; } = null!;

        [BindRequired]
        public int? ExpectedRevision { get; set; }

        public string? Caption { get; set; }
        public bool? IsDefect { get; set; }
    }
}

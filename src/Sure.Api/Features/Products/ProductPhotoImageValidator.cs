using SkiaSharp;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    public sealed class ValidatedProductPhoto
    {
        public string ContentType { get; }
        public string Extension { get; }

        public ValidatedProductPhoto(string contentType, string extension)
        {
            ContentType = contentType;
            Extension = extension;
        }
    }

    public static class ProductPhotoImageValidator
    {
        public const int MaxPhotoBytes = 10485760;
        public const long MaxPhotoPixels = 30000000;

        public static ValidatedProductPhoto Validate(
            ReadOnlyMemory<byte> bytes, string? declaredContentType)
        {
            if (bytes.Length > MaxPhotoBytes)
            {
                throw new BusinessException(ApiErrorCode.RequestBodyTooLarge);
            }

            if (bytes.IsEmpty)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            using SKData data = SKData.CreateCopy(bytes.Span);
            using SKCodec? codec = SKCodec.Create(data);
            if (codec == null)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            string contentType;
            string extension;
            switch (codec.EncodedFormat)
            {
                case SKEncodedImageFormat.Jpeg:
                    contentType = "image/jpeg";
                    extension = ".jpg";
                    break;
                case SKEncodedImageFormat.Png:
                    contentType = "image/png";
                    extension = ".png";
                    break;
                case SKEncodedImageFormat.Webp:
                    contentType = "image/webp";
                    extension = ".webp";
                    break;
                default:
                    throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            if (!string.Equals(contentType, declaredContentType, StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            SKImageInfo info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0 ||
                (long)info.Width * info.Height > MaxPhotoPixels)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            using SKBitmap bitmap = new SKBitmap(info);
            if (bitmap.GetPixels() == IntPtr.Zero ||
                codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoInvalid);
            }

            return new ValidatedProductPhoto(contentType, extension);
        }
    }
}

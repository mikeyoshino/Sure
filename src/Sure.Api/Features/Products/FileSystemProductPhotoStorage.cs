using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Sure.Api.Contracts;

namespace Sure.Api.Features.Products
{
    /// <summary>
    /// Development-only storage. Keep the configured root private to the API process:
    /// a local operator with write access to it can replace files or symbolic links.
    /// </summary>
    public sealed class FileSystemProductPhotoStorage : IProductPhotoStorage
    {
        private static readonly Regex KeyPattern = new Regex(
            @"\A[0-9a-f]{64}\.(jpg|png|webp)\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private readonly string _root;

        public FileSystemProductPhotoStorage(string configuredRoot)
        {
            if (string.IsNullOrWhiteSpace(configuredRoot))
            {
                throw new InvalidOperationException("The product photo storage root must be configured.");
            }

            _root = Path.GetFullPath(configuredRoot);
        }

        public async Task<StoredProductPhoto> StoreImmutableAsync(
            ReadOnlyMemory<byte> bytes, string? declaredContentType,
            CancellationToken cancellationToken)
        {
            ValidatedProductPhoto image = ProductPhotoImageValidator.Validate(bytes, declaredContentType);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_root);
            string key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)) + image.Extension;
            string path = GetValidatedPath(key);
            bool created = false;
            try
            {
                await using (FileStream stream = new FileStream(
                    path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    65536, FileOptions.Asynchronous))
                {
                    created = true;
                    await stream.WriteAsync(bytes, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                return new StoredProductPhoto(key, image.ContentType);
            }
            catch
            {
                if (created)
                {
                    ClearReadOnlyAndDelete(path);
                }

                throw;
            }
        }

        public string GetReadUrl(string immutableStorageKey)
        {
            string path = GetValidatedPath(immutableStorageKey);
            if (!File.Exists(path) || IsSymbolicLink(path))
            {
                throw new InvalidOperationException("The immutable product photo is missing.");
            }

            return "/photos/" + immutableStorageKey;
        }

        public Task<StoredProductPhotoFile> OpenReadAsync(
            string immutableStorageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!KeyPattern.IsMatch(immutableStorageKey))
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            }

            string path = GetValidatedPath(immutableStorageKey);
            if (!File.Exists(path) || IsSymbolicLink(path))
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            }

            string contentType = GetContentType(immutableStorageKey);
            try
            {
                FileStream stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                return Task.FromResult(new StoredProductPhotoFile(stream, contentType));
            }
            catch (FileNotFoundException)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            }
            catch (DirectoryNotFoundException)
            {
                throw new BusinessException(ApiErrorCode.ProductPhotoNotFound);
            }
        }

        public Task DeleteOrphanAsync(
            string immutableStorageKey, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = GetValidatedPath(immutableStorageKey);
            if (File.Exists(path) && !IsSymbolicLink(path))
            {
                ClearReadOnlyAndDelete(path);
            }

            return Task.CompletedTask;
        }

        public IReadOnlyList<string> GetStaleKeys(DateTimeOffset cutoff)
        {
            if (!Directory.Exists(_root))
            {
                return Array.Empty<string>();
            }

            List<string> keys = new List<string>();
            foreach (string path in Directory.EnumerateFiles(_root))
            {
                string key = Path.GetFileName(path);
                if (!KeyPattern.IsMatch(key) || IsSymbolicLink(path))
                {
                    continue;
                }

                if (File.GetLastWriteTimeUtc(path) <= cutoff.UtcDateTime)
                {
                    keys.Add(key);
                }
            }

            return keys;
        }

        private string GetValidatedPath(string key)
        {
            if (!KeyPattern.IsMatch(key))
            {
                throw new InvalidOperationException("Invalid immutable product photo key.");
            }

            return Path.Combine(_root, key);
        }

        private static bool IsSymbolicLink(string path)
        {
            FileInfo file = new FileInfo(path);
            return file.LinkTarget != null || (file.Attributes & FileAttributes.ReparsePoint) != 0;
        }

        private static string GetContentType(string key)
        {
            if (key.EndsWith(".jpg", StringComparison.Ordinal))
            {
                return "image/jpeg";
            }

            if (key.EndsWith(".png", StringComparison.Ordinal))
            {
                return "image/png";
            }

            return "image/webp";
        }

        private static void ClearReadOnlyAndDelete(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            FileAttributes originalAttributes = File.GetAttributes(path);
            File.SetAttributes(path, originalAttributes & ~FileAttributes.ReadOnly);
            try
            {
                File.Delete(path);
            }
            catch (Exception deletionException)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.SetAttributes(path, originalAttributes);
                    }
                }
                catch (Exception restoreException)
                {
                    throw new AggregateException(
                        "Could not delete or restore immutable product photo attributes.",
                        deletionException, restoreException);
                }

                throw;
            }
        }
    }
}

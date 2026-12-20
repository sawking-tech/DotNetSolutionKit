using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using NamespaceRoot.ProductName.Common.Exceptions;
using Microsoft.Extensions.Logging;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.S3;

/// <summary>
/// S3 SDK implementation of <see cref="IS3ObjectStorage"/>.
/// AmazonS3Exception is translated to domain exceptions here; callers stay SDK-free.
/// </summary>
internal sealed class S3ObjectStorage : IS3ObjectStorage, IDisposable
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucket;
    private readonly ILogger<S3ObjectStorage> _logger;

    public S3ObjectStorage(IS3Settings settings, ILogger<S3ObjectStorage> logger)
        : this(CreateClient(settings), settings.BucketName, logger)
    {
    }

    internal S3ObjectStorage(IAmazonS3 s3, string bucket, ILogger<S3ObjectStorage> logger)
    {
        _s3 = s3;
        _bucket = bucket;
        _logger = logger;
    }

    private static AmazonS3Client CreateClient(IS3Settings settings) =>
        new(
            new BasicAWSCredentials(settings.AccessKey, settings.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = settings.ServiceUrl,
                ForcePathStyle = settings.ForcePathStyle,
                // A broken endpoint must fail fast, so a caller with a fallback uses it at once; the
                // SDK defaults (100 s timeout × 4 retries) pin the request thread for minutes and turn
                // a missing storage server into a request that seems to hang.
                Timeout = TimeSpan.FromSeconds(2),
                MaxErrorRetry = 1,
            });

    /// <inheritdoc />
    public async Task PutAsync(string key, byte[] data, string contentType, CancellationToken ct = default)
    {
        using var stream = new MemoryStream(data, writable: false);
        await PutAsync(key, stream, contentType, ct);
    }

    /// <inheritdoc />
    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        try
        {
            await _s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucket,
                Key = key,
                InputStream = content,
                AutoCloseStream = false,
                ContentType = contentType,
            }, ct);
            _logger.LogDebug("S3: PUT {Bucket}/{Key}", _bucket, key);
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: PUT {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to store object '{key}'.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> GetBytesAsync(string key, CancellationToken ct = default)
    {
        try
        {
            using var response = await _s3.GetObjectAsync(_bucket, key, ct);
            using var ms = new MemoryStream();
            await response.ResponseStream.CopyToAsync(ms, ct);
            return ms.ToArray();
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException($"S3 object '{key}' not found in bucket '{_bucket}'.");
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: GET bytes {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to read object '{key}'.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<Stream> GetStreamAsync(string key, CancellationToken ct = default)
    {
        GetObjectResponse? response = null;
        try
        {
            response = await _s3.GetObjectAsync(_bucket, key, ct);
            var stream = new ResponseBoundStream(response);
            response = null;
            return stream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException($"S3 object '{key}' not found in bucket '{_bucket}'.");
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: GET stream {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to read object '{key}'.", ex);
        }
        finally
        {
            response?.Dispose();
        }
    }

    /// <inheritdoc />
    public async Task<string> GetTextAsync(string key, CancellationToken ct = default)
    {
        try
        {
            using var response = await _s3.GetObjectAsync(_bucket, key, ct);
            using var reader = new StreamReader(response.ResponseStream);
            return await reader.ReadToEndAsync(ct);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException($"S3 object '{key}' not found in bucket '{_bucket}'.");
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: GET text {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to read object '{key}'.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListKeysAsync(string prefix, CancellationToken ct = default)
    {
        try
        {
            var keys = new List<string>();
            var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = prefix };

            ListObjectsV2Response response;
            do
            {
                response = await _s3.ListObjectsV2Async(request, ct);
                // SDK 4 leaves an empty list null instead of empty.
                keys.AddRange(response.S3Objects?.Select(o => o.Key) ?? []);
                request.ContinuationToken = response.NextContinuationToken;
            }
            while (response.IsTruncated == true);

            return keys;
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: LIST {Bucket}/{Prefix} failed", _bucket, prefix);
            throw new StorageException($"Failed to list objects under '{prefix}'.", ex);
        }
    }

    /// <inheritdoc />
    public Task<Uri> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default)
    {
        var url = _s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _bucket,
            Key = key,
            Expires = DateTime.UtcNow.Add(ttl),
            Verb = HttpVerb.GET,
        });
        return Task.FromResult(new Uri(url));
    }

    /// <inheritdoc />
    public async Task CopyAsync(string sourceKey, string targetKey, CancellationToken ct = default)
    {
        try
        {
            await _s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = _bucket,
                SourceKey = sourceKey,
                DestinationBucket = _bucket,
                DestinationKey = targetKey,
            }, ct);
            _logger.LogDebug("S3: COPY {Bucket}/{Source} -> {Bucket}/{Target}", _bucket, sourceKey, _bucket, targetKey);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException($"S3 object '{sourceKey}' not found in bucket '{_bucket}'.");
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: COPY {Bucket}/{Source} -> {Bucket}/{Target} failed", _bucket, sourceKey, _bucket, targetKey);
            throw new StorageException($"Failed to copy object '{sourceKey}' to '{targetKey}'.", ex);
        }
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await _s3.DeleteObjectAsync(_bucket, key, ct);
            _logger.LogDebug("S3: DELETE {Bucket}/{Key}", _bucket, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Idempotent: the object was already gone. Nothing to do.
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: DELETE {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to delete object '{key}'.", ex);
        }
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await _s3.GetObjectMetadataAsync(_bucket, key, ct);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
        catch (AmazonS3Exception ex)
        {
            _logger.LogError(ex, "S3: HEAD {Bucket}/{Key} failed", _bucket, key);
            throw new StorageException($"Failed to probe object '{key}'.", ex);
        }
    }

    public void Dispose() => _s3.Dispose();

    private sealed class ResponseBoundStream : Stream
    {
        private readonly GetObjectResponse _response;
        private readonly Stream _inner;
        private int _disposed;

        public ResponseBoundStream(GetObjectResponse response)
        {
            _response = response;
            _inner = response.ResponseStream ?? throw new InvalidOperationException("S3 response returned a null stream.");
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();
        public override Task FlushAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => _inner.Read(buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);

        public override void CopyTo(Stream destination, int bufferSize) => _inner.CopyTo(destination, bufferSize);

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            _inner.CopyToAsync(destination, bufferSize, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                try
                {
                    await _inner.DisposeAsync();
                }
                finally
                {
                    _response.Dispose();
                }
            }

            GC.SuppressFinalize(this);
        }
    }
}

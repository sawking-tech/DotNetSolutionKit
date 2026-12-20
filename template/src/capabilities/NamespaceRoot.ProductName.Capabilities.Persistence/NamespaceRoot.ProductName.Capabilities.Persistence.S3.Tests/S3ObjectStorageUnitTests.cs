using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NamespaceRoot.ProductName.Common.Exceptions;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.S3.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal class S3ObjectStorageUnitTests
{
    private const string Bucket = "test-bucket";

    [Test(Description = "PutAsync(Stream) sets AutoCloseStream to false and passes the caller stream directly")]
    public async Task Should_StreamUpload_WithoutClosingCallerStream()
    {
        var s3 = new Mock<IAmazonS3>();
        PutObjectRequest? captured = null;
        s3.Setup(c => c.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((req, _) => captured = req)
            .ReturnsAsync(new PutObjectResponse());

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);
        using var content = new MemoryStream(Encoding.UTF8.GetBytes("payload"), writable: false);

        await storage.PutAsync("docs/a.txt", content, "text/plain");

        captured.ShouldNotBeNull();
        captured!.BucketName.ShouldBe(Bucket);
        captured.Key.ShouldBe("docs/a.txt");
        captured.ContentType.ShouldBe("text/plain");
        captured.AutoCloseStream.ShouldBeFalse();
        captured.InputStream.ShouldBeSameAs(content);
        content.CanRead.ShouldBeTrue();
    }

    [Test(Description = "PutAsync(byte[]) delegates to PutAsync(Stream) with AutoCloseStream set to false")]
    public async Task Should_DelegateByteUpload_ToStreamUpload()
    {
        var s3 = new Mock<IAmazonS3>();
        PutObjectRequest? captured = null;
        byte[]? uploadedBytes = null;
        s3.Setup(c => c.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((req, _) =>
            {
                captured = req;
                using var copy = new MemoryStream();
                req.InputStream.CopyTo(copy);
                uploadedBytes = copy.ToArray();
            })
            .ReturnsAsync(new PutObjectResponse());

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);
        var payload = Encoding.UTF8.GetBytes("hello bytes");

        await storage.PutAsync("docs/b.txt", payload, "application/octet-stream");

        captured.ShouldNotBeNull();
        captured!.AutoCloseStream.ShouldBeFalse();
        uploadedBytes.ShouldBe(payload);
    }

    [Test(Description = "PutAsync(Stream) translates AmazonS3Exception into StorageException")]
    public async Task Should_TranslateS3Exception_OnStreamUpload()
    {
        var s3 = new Mock<IAmazonS3>();
        s3.Setup(c => c.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("boom") { StatusCode = HttpStatusCode.ServiceUnavailable });

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);
        using var content = new MemoryStream([1, 2, 3], writable: false);

        await Should.ThrowAsync<StorageException>(() => storage.PutAsync("docs/fail.bin", content, "application/octet-stream"));
    }

    [TestCase(false, TestName = "GetStreamAsync disposes inner stream on sync Dispose")]
    [TestCase(true, TestName = "GetStreamAsync disposes inner stream on async DisposeAsync")]
    public async Task Should_DisposeResponseAndInnerStream_WhenReturnedStreamIsDisposed(bool disposeAsync)
    {
        var payload = Encoding.UTF8.GetBytes("stream content");
        var inner = new TrackingStream(payload);
        var response = new GetObjectResponse { ResponseStream = inner };

        var s3 = new Mock<IAmazonS3>();
        s3.Setup(c => c.GetObjectAsync(Bucket, "docs/s.txt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);
        var stream = await storage.GetStreamAsync("docs/s.txt");

        stream.CanRead.ShouldBeTrue();
        stream.CanSeek.ShouldBeFalse();
        stream.CanWrite.ShouldBeFalse();

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        copy.ToArray().ShouldBe(payload);

        inner.SyncDisposeCount.ShouldBe(0);
        inner.AsyncDisposeCount.ShouldBe(0);

        if (disposeAsync)
        {
            await stream.DisposeAsync();
            inner.AsyncDisposeCount.ShouldBe(1);
            // ResponseBoundStream calls GetObjectResponse.Dispose() in finally after DisposeAsync().
            inner.SyncDisposeCount.ShouldBe(1);
        }
        else
        {
            stream.Dispose();
            inner.SyncDisposeCount.ShouldBe(1);
            inner.AsyncDisposeCount.ShouldBe(0);
        }
    }

    [Test(Description = "GetStreamAsync throws when the SDK response carries a null stream")]
    public async Task Should_Throw_WhenResponseStreamIsNull()
    {
        var response = new GetObjectResponse { ResponseStream = null };
        var s3 = new Mock<IAmazonS3>();
        s3.Setup(c => c.GetObjectAsync(Bucket, "docs/null.txt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);

        await Should.ThrowAsync<InvalidOperationException>(() => storage.GetStreamAsync("docs/null.txt"));
    }

    [TestCase(HttpStatusCode.NotFound, typeof(NotFoundException))]
    [TestCase(HttpStatusCode.InternalServerError, typeof(StorageException))]
    public async Task Should_TranslateS3Exception_OnGetStreamAsync(HttpStatusCode statusCode, Type expectedException)
    {
        var s3 = new Mock<IAmazonS3>();
        s3.Setup(c => c.GetObjectAsync(Bucket, "docs/err.txt", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("s3 error") { StatusCode = statusCode });

        using var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);

        var ex = await Should.ThrowAsync<Exception>(() => storage.GetStreamAsync("docs/err.txt"));
        ex.ShouldBeOfType(expectedException);
    }

    [Test(Description = "Disposing S3ObjectStorage disposes the underlying S3 client")]
    public void Should_DisposeUnderlyingClient()
    {
        var s3 = new Mock<IAmazonS3>();
        var storage = new S3ObjectStorage(s3.Object, Bucket, NullLogger<S3ObjectStorage>.Instance);

        storage.Dispose();

        s3.Verify(c => c.Dispose(), Times.Once);
    }

    [Test(Description = "NullS3ObjectStorage accepts both byte and stream writes without closing caller stream and returns empty reads")]
    public async Task Should_HandleBothByteAndStreamPaths_WhenUsingNullStorage()
    {
        var storage = new NullS3ObjectStorage(NullLogger<NullS3ObjectStorage>.Instance);
        using var upload = new MemoryStream(Encoding.UTF8.GetBytes("ignored"), writable: false);

        await storage.PutAsync("a.txt", Encoding.UTF8.GetBytes("ignored"), "text/plain");
        await storage.PutAsync("b.txt", upload, "text/plain");

        upload.CanRead.ShouldBeTrue();
        (await storage.GetBytesAsync("a.txt")).ShouldBeEmpty();

        await using var stream = await storage.GetStreamAsync("b.txt");
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        copy.ToArray().ShouldBeEmpty();
    }

    private sealed class TrackingStream(byte[] data) : MemoryStream(data, writable: false)
    {
        public int SyncDisposeCount { get; private set; }
        public int AsyncDisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                SyncDisposeCount++;
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            AsyncDisposeCount++;
            return ValueTask.CompletedTask;
        }
    }
}

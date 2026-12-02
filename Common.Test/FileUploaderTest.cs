using System.Text;
using Common.Models.Transfer;
using Common.Transfer.Http;

namespace Common.Test.Transfer.Http;

public sealed class FileUploaderTest
{
    [Fact]
    public async Task Multipart_Should_Serialize_From_Current_Position_And_Leave_Stream_Open()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("skip-payload"));
        source.Position = 5;
        using var destination = new MemoryStream();
        using (var multipart = new FileUploader().CreateMultipartContent(
            [new FileUploadItem { Content = source, FileName = "file.txt" }]))
        {
            await multipart.CopyToAsync(destination, TestContext.Current.CancellationToken);
        }

        string body = Encoding.UTF8.GetString(destination.ToArray());
        Assert.Contains("payload", body, StringComparison.Ordinal);
        Assert.DoesNotContain("skip-payload", body, StringComparison.Ordinal);
        Assert.True(source.CanRead);
    }

    [Fact]
    public async Task Cancelled_Upload_Should_Leave_Stream_Open()
    {
        using var source = new MemoryStream([1, 2, 3]);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileUploader().UploadStream(
            "http://127.0.0.1:1", source, "file.txt", cancellationToken: cancellation.Token));

        Assert.True(source.CanRead);
    }
}

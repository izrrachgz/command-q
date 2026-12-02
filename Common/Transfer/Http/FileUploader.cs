using System.Net;
using System.Net.Mime;
using Common.Models.Transfer;

namespace Common.Transfer.Http
{
    /// <summary>
    /// Helper for sending multipart/form-data file uploads with reusable request and content headers.
    /// </summary>
    public sealed class FileUploader
    {
        /// <summary>
        /// Headers applied to each upload request.
        /// </summary>
        public Dictionary<string, string> Headers { get; } = [];

        /// <summary>
        /// Headers applied to each file content part.
        /// </summary>
        public Dictionary<string, string> ContentHeaders { get; } = [];

        /// <summary>
        /// Creates a file uploader without preconfigured headers.
        /// </summary>
        public FileUploader()
        {
        }

        /// <summary>
        /// Creates a file uploader with request headers that are applied to every upload request.
        /// </summary>
        public FileUploader(Dictionary<string, string> headers)
        {
            AddHeaders(headers);
        }

        /// <summary>
        /// Adds or replaces a request header.
        /// </summary>
        public FileUploader AddHeader(string name, string value)
        {
            Headers[name] = value;

            return this;
        }

        /// <summary>
        /// Adds or replaces a set of request headers.
        /// </summary>
        public FileUploader AddHeaders(Dictionary<string, string> headers)
        {
            foreach (var header in headers)
                AddHeader(header.Key, header.Value);

            return this;
        }

        /// <summary>
        /// Adds or replaces a header applied to each file content part.
        /// </summary>
        public FileUploader AddContentHeader(string name, string value)
        {
            ContentHeaders[name] = value;

            return this;
        }

        /// <summary>
        /// Adds or replaces a set of headers applied to each file content part.
        /// </summary>
        public FileUploader AddContentHeaders(Dictionary<string, string> headers)
        {
            foreach (var header in headers)
                AddContentHeader(header.Key, header.Value);

            return this;
        }

        /// <summary>
        /// Removes all configured request headers.
        /// </summary>
        public FileUploader ClearHeaders()
        {
            Headers.Clear();

            return this;
        }

        /// <summary>
        /// Removes all configured file content headers.
        /// </summary>
        public FileUploader ClearContentHeaders()
        {
            ContentHeaders.Clear();

            return this;
        }

        /// <summary>
        /// Opens a file from disk and uploads it as a single multipart file part.
        /// </summary>
        public async Task<HttpResponseMessage> UploadFile(string baseUrl, string filePath, string? path = null, string name = "file", Dictionary<string, string>? fields = null, string contentType = MediaTypeNames.Application.Octet, Dictionary<string, object>? queryParams = null, CancellationToken cancellationToken = default)
        {
            await using var file = File.OpenRead(filePath);

            var item = new FileUploadItem
            {
                Content = file,
                FileName = Path.GetFileName(filePath),
                Name = name,
                ContentType = contentType
            };

            return await Upload(baseUrl, item, path, fields, queryParams, cancellationToken);
        }

        /// <summary>
        /// Uploads an existing stream as a single multipart file part. The caller owns the stream lifetime.
        /// </summary>
        public async Task<HttpResponseMessage> UploadStream(string baseUrl, Stream stream, string fileName, string? path = null, string name = "file", Dictionary<string, string>? fields = null, string contentType = MediaTypeNames.Application.Octet, Dictionary<string, object>? queryParams = null, CancellationToken cancellationToken = default)
        {
            var item = new FileUploadItem
            {
                Content = stream,
                FileName = fileName,
                Name = name,
                ContentType = contentType
            };

            return await Upload(baseUrl, item, path, fields, queryParams, cancellationToken);
        }

        /// <summary>
        /// Uploads a byte array as a single multipart file part.
        /// </summary>
        public async Task<HttpResponseMessage> UploadBytes(string baseUrl, byte[] bytes, string fileName, string? path = null, string name = "file", Dictionary<string, string>? fields = null, string contentType = MediaTypeNames.Application.Octet, Dictionary<string, object>? queryParams = null, CancellationToken cancellationToken = default)
        {
            await using var stream = new MemoryStream(bytes);

            return await UploadStream(baseUrl, stream, fileName, path, name, fields, contentType, queryParams, cancellationToken);
        }

        /// <summary>
        /// Uploads one file item as multipart/form-data.
        /// </summary>
        public async Task<HttpResponseMessage> Upload(string baseUrl, FileUploadItem file, string? path = null, Dictionary<string, string>? fields = null, Dictionary<string, object>? queryParams = null, CancellationToken cancellationToken = default)
        {
            return await Upload(baseUrl, [file], path, fields, queryParams, cancellationToken);
        }

        /// <summary>
        /// Uploads one or more file items as multipart/form-data.
        /// </summary>
        public async Task<HttpResponseMessage> Upload(string baseUrl, IEnumerable<FileUploadItem> files, string? path = null, Dictionary<string, string>? fields = null, Dictionary<string, object>? queryParams = null, CancellationToken cancellationToken = default)
        {
            using var content = CreateMultipartContent(files, fields);
            using HttpClient client = new()
            {
                BaseAddress = new(baseUrl),
            };

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, new HttpCall().BuildUri(path, queryParams))
                {
                    Content = content
                };

                ApplyHeaders(request);

                return await client.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }
        }

        /// <summary>
        /// Creates multipart/form-data content with optional text fields and file parts.
        /// The caller owns the returned content and the file streams.
        /// </summary>
        public MultipartFormDataContent CreateMultipartContent(IEnumerable<FileUploadItem> files, Dictionary<string, string>? fields = null)
        {
            var multipart = new MultipartFormDataContent();
            HttpContent? unattached = null;

            try
            {
                foreach (var field in fields ?? [])
                {
                    unattached = new StringContent(field.Value);
                    multipart.Add(unattached, field.Key);
                    unattached = null;
                }

                foreach (var file in files)
                {
                    ArgumentNullException.ThrowIfNull(file.Content);
                    var streamContent = new StreamContent(new BorrowedUploadStream(file.Content));
                    unattached = streamContent;
                    streamContent.Headers.ContentType = new(file.ContentType);
                    ApplyContentHeaders(streamContent);

                    foreach (var header in file.Headers)
                        streamContent.Headers.TryAddWithoutValidation(header.Key, header.Value);

                    multipart.Add(streamContent, file.Name, file.FileName);
                    unattached = null;
                }

                return multipart;
            }
            catch
            {
                unattached?.Dispose();
                multipart.Dispose();
                throw;
            }
        }

        private void ApplyHeaders(HttpRequestMessage request)
        {
            foreach (var header in Headers)
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        private void ApplyContentHeaders(HttpContent content)
        {
            foreach (var header in ContentHeaders)
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        // Multipart content can dispose this read-only view without closing the caller's stream.
        private sealed class BorrowedUploadStream(Stream source) : Stream
        {
            public override bool CanRead => source.CanRead;
            public override bool CanSeek => source.CanSeek;
            public override bool CanWrite => false;
            public override long Length => source.Length;

            public override long Position
            {
                get => source.Position;
                set => source.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);
            public override int Read(Span<byte> buffer) => source.Read(buffer);
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                source.ReadAsync(buffer, offset, count, cancellationToken);
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                source.ReadAsync(buffer, cancellationToken);
            public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
                source.CopyToAsync(destination, bufferSize, cancellationToken);
            public override long Seek(long offset, SeekOrigin origin) => source.Seek(offset, origin);
            public override void Flush() => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}

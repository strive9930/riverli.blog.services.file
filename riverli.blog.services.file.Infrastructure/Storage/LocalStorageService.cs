using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using riverli.blog.services.file.Application.Constants;
using riverli.blog.services.file.Application.Interfaces;

namespace riverli.blog.services.file.Infrastructure.Storage;

/// <summary>
/// 本地文件存储服务
/// P0 安全封口：所有按路径操作（上传/下载/删除/缩略图）统一经 ResolveUnderRoot 做
/// 存储根目录包含性校验，最终物理路径必须位于根目录内，防桶穿越与 DB 路径污染逃逸。
/// </summary>
public class LocalStorageService : IStorageService
{
    private readonly LocalStorageOptions _options;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<LocalStorageService> _logger;

    public LocalStorageService(
        IOptions<LocalStorageOptions> options,
        IHttpContextAccessor httpContextAccessor,
        ILogger<LocalStorageService> logger)
    {
        _options = options.Value;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    /// <summary>
    /// 将相对存储路径解析为根目录内的物理路径；越界（..、绝对路径、盘符等）返回 null。
    /// </summary>
    private string? ResolveUnderRoot(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.IndexOf('\0') >= 0)
            return null;

        // 统一分隔符，Windows 风格反斜杠也不能绕过校验
        var normalized = relativePath.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized))
            return null;

        var rootFull = Path.GetFullPath(_options.RootPath);
        var rootWithSeparator = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        var candidate = Path.GetFullPath(Path.Combine(rootFull, normalized));

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        // 必须严格位于根目录之内（不等于根目录本身）
        return candidate.StartsWith(rootWithSeparator, comparison) ? candidate : null;
    }

    public async Task<StorageResult> UploadAsync(
        string fileName, string contentType, Stream stream, string bucket,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // P0：桶名白名单校验（单段目录名），防桶路径穿越
            if (!FileSecurity.IsValidBucket(bucket))
                return StorageResult.Fail("存储桶名称不合法");

            // 生成唯一存储名；扩展名只保留字母数字，防异常扩展名拼路径
            var extension = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
            if (extension.Length is 0 or > 10 || !extension.All(char.IsAsciiLetterOrDigit))
                return StorageResult.Fail("文件扩展名不合法");
            var storedName = $"{Guid.NewGuid():N}.{extension}";

            // 按日期分目录存储
            var datePath = DateTime.UtcNow.ToString("yyyy/MM/dd");
            var relativePath = Path.Combine(bucket, datePath, storedName);
            var fullPath = ResolveUnderRoot(relativePath);
            if (fullPath is null)
                return StorageResult.Fail("存储路径不合法");

            // 确保目录存在
            var directory = Path.GetDirectoryName(fullPath)!;
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            // 写入文件
            await using var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write);
            await stream.CopyToAsync(fileStream, cancellationToken);

            var fileSize = new FileInfo(fullPath).Length;
            var url = GetFileUrl(relativePath);

            // 图片尺寸：无第三方依赖、只解析文件头（PNG/JPEG/GIF/WebP/BMP），失败不影响上传。
            // 真实缩略图/WebP 转码/裁剪需要图像库（SkiaSharp 或 SixLabors.ImageSharp），
            // 当前各 csproj 均未引用，按约束不引入新依赖，thumbnailUrl 保持 null，方案见报告。
            var (width, height) = TryReadImageSize(fullPath, extension);
            string? thumbnailUrl = null;

            _logger.LogInformation("文件已存储: {StoredName}, 路径: {RelativePath}, 大小: {FileSize}",
                storedName, relativePath, fileSize);

            return StorageResult.Ok(storedName, relativePath, url, fileSize, width, height, thumbnailUrl);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "文件存储失败: {FileName}", fileName);
            return StorageResult.Fail(ex.Message);
        }
    }

    public Task<Stream?> DownloadAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveUnderRoot(storagePath);
        if (fullPath is null || !File.Exists(fullPath))
            return Task.FromResult<Stream?>(null);

        var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
        return Task.FromResult<Stream?>(stream);
    }

    public Task<bool> DeleteAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var fullPath = ResolveUnderRoot(storagePath);
            if (fullPath is null)
            {
                // DB 路径被污染指向根目录外时拒绝删除，避免误删任意文件
                _logger.LogWarning("拒绝删除存储根目录外的路径: {StoragePath}", storagePath);
                return Task.FromResult(false);
            }

            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
                _logger.LogInformation("文件已删除: {StoragePath}", storagePath);
            }

            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "文件删除失败: {StoragePath}", storagePath);
            return Task.FromResult(false);
        }
    }

    public string GetFileUrl(string storagePath)
    {
        var request = _httpContextAccessor.HttpContext?.Request;
        if (request is null)
            return $"/files/{storagePath.Replace('\\', '/')}";

        var baseUrl = $"{request.Scheme}://{request.Host}";
        return $"{baseUrl}/{_options.RequestPath.Trim('/')}/{storagePath.Replace('\\', '/')}";
    }

    /// <summary>
    /// 解析图片文件头得到像素尺寸（不解码像素、无第三方依赖）。
    /// 只读文件前 256KB；任何异常/格式不符都返回 (null, null)，绝不阻断上传链路。
    /// </summary>
    private static (int? Width, int? Height) TryReadImageSize(string fullPath, string extension)
    {
        if (extension is not ("png" or "jpg" or "jpeg" or "gif" or "webp" or "bmp"))
            return (null, null);
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
            var buffer = new byte[256 * 1024];
            var length = stream.Read(buffer, 0, buffer.Length);
            if (length < 10)
                return (null, null);

            int width = 0, height = 0;
            if (extension == "png" && length >= 24
                && buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47)
            {
                width = ReadBigEndianInt32(buffer, 16);
                height = ReadBigEndianInt32(buffer, 20);
            }
            else if (extension == "gif" && length >= 10
                && buffer[0] == (byte)'G' && buffer[1] == (byte)'I' && buffer[2] == (byte)'F')
            {
                width = buffer[6] | (buffer[7] << 8);
                height = buffer[8] | (buffer[9] << 8);
            }
            else if (extension == "bmp" && length >= 26
                && buffer[0] == (byte)'B' && buffer[1] == (byte)'M')
            {
                width = ReadLittleEndianInt32(buffer, 18);
                height = Math.Abs(ReadLittleEndianInt32(buffer, 22));
            }
            else if (extension == "webp" && length >= 30
                && buffer[0] == (byte)'R' && buffer[1] == (byte)'I'
                && buffer[8] == (byte)'W' && buffer[9] == (byte)'E')
            {
                var chunk = System.Text.Encoding.ASCII.GetString(buffer, 12, 4);
                if (chunk == "VP8X")
                {
                    width = 1 + (buffer[24] | (buffer[25] << 8) | (buffer[26] << 16));
                    height = 1 + (buffer[27] | (buffer[28] << 8) | (buffer[29] << 16));
                }
                else if (chunk == "VP8L" && buffer[20] == 0x2F)
                {
                    var bits = ReadLittleEndianInt32(buffer, 21);
                    width = 1 + (bits & 0x3FFF);
                    height = 1 + ((bits >> 14) & 0x3FFF);
                }
                else if (chunk == "VP8 " && buffer[23] == 0x9D && buffer[24] == 0x01 && buffer[25] == 0x2A)
                {
                    width = (buffer[26] | (buffer[27] << 8)) & 0x3FFF;
                    height = (buffer[28] | (buffer[29] << 8)) & 0x3FFF;
                }
            }
            else if (extension is "jpg" or "jpeg"
                && buffer[0] == 0xFF && buffer[1] == 0xD8)
            {
                // 扫描 JPEG 段找 SOF0/SOF1/SOF2（0xC0-0xC2，排除 DHT/JPG/DAC）
                var offset = 2;
                while (offset + 9 < length)
                {
                    if (buffer[offset] != 0xFF)
                        break;
                    var marker = buffer[offset + 1];
                    if (marker is 0xC0 or 0xC1 or 0xC2)
                    {
                        height = (buffer[offset + 5] << 8) | buffer[offset + 6];
                        width = (buffer[offset + 7] << 8) | buffer[offset + 8];
                        break;
                    }
                    var segmentLength = (buffer[offset + 2] << 8) | buffer[offset + 3];
                    if (segmentLength < 2)
                        break;
                    offset += 2 + segmentLength;
                }
            }

            return width is > 0 and <= 100000 && height is > 0 and <= 100000
                ? (width, height)
                : (null, null);
        }
        catch
        {
            return (null, null);
        }
    }

    private static int ReadBigEndianInt32(byte[] buffer, int offset)
        => (buffer[offset] << 24) | (buffer[offset + 1] << 16)
            | (buffer[offset + 2] << 8) | buffer[offset + 3];

    private static int ReadLittleEndianInt32(byte[] buffer, int offset)
        => buffer[offset] | (buffer[offset + 1] << 8)
            | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);

    public async Task<StorageResult?> GenerateThumbnailAsync(
        string storagePath, int maxWidth = 200, int maxHeight = 200,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var fullPath = ResolveUnderRoot(storagePath);
            if (fullPath is null || !File.Exists(fullPath)) return null;

            var extension = Path.GetExtension(storagePath).TrimStart('.').ToLowerInvariant();
            if (extension is "svg" or "svg+xml" or "gif") return null; // 跳过 SVG 和 GIF
            if (extension.Length is 0 or > 10 || !extension.All(char.IsAsciiLetterOrDigit)) return null;

            // 注意：当前无图像库依赖，这里只是原图复制占位（thumb 文件与原图同尺寸），
            // 不是真实缩略图；前端不要指望它省流量。真实缩放/WebP 需引入
            // SkiaSharp 或 SixLabors.ImageSharp 后在此处解码→缩放→编码，并回填 ThumbnailUrl。
            var dir = Path.GetDirectoryName(storagePath.Replace('\\', '/'));
            if (string.IsNullOrEmpty(dir)) return null;
            var fileName = Path.GetFileNameWithoutExtension(storagePath);
            var thumbName = $"{FileConstants.ThumbnailPrefix}{fileName}.{extension}";
            var thumbRelativePath = Path.Combine(dir, thumbName);
            var thumbFullPath = ResolveUnderRoot(thumbRelativePath);
            if (thumbFullPath is null) return null;

            // 简单复制（实际项目应使用图片处理库如 SkiaSharp/SixLabors.ImageSharp）
            await using var sourceStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
            await using var destStream = new FileStream(thumbFullPath, FileMode.Create, FileAccess.Write);
            await sourceStream.CopyToAsync(destStream, cancellationToken);

            return StorageResult.Ok(thumbName, thumbRelativePath, GetFileUrl(thumbRelativePath),
                new FileInfo(thumbFullPath).Length);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "缩略图生成失败: {StoragePath}", storagePath);
            return null;
        }
    }

    /// <summary>
    /// 本地存储配置
    /// </summary>
    public class LocalStorageOptions
    {
        /// <summary>
        /// 文件存储根路径
        /// </summary>
        public string RootPath { get; set; } = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");

        /// <summary>
        /// HTTP 请求路径前缀
        /// </summary>
        public string RequestPath { get; set; } = "uploads";
    }
}

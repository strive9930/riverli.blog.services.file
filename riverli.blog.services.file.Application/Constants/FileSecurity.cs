using System.Security.Claims;
using RiverLi.DDD.Core.Application.Common.Interfaces;

namespace riverli.blog.services.file.Application.Constants;

/// <summary>
/// 文件服务安全校验：上传类型白名单（扩展名 + MIME 配对）、存储桶名称校验、
/// 所有者/管理员判定。P0 安全封口新增，控制器与处理器统一走这里，避免各处规则漂移。
/// 注意：SVG 仍在白名单内（前端在用），但 SVG 可内嵌脚本，属残余风险；
/// 部署侧应对 /uploads 增加 Content-Security-Policy: sandbox 与 X-Content-Type-Options: nosniff。
/// </summary>
public static class FileSecurity
{
    /// <summary>扩展名（小写、不含点）到允许的 MIME 列表（含常见别名，防浏览器差异误杀）。</summary>
    private static readonly IReadOnlyDictionary<string, string[]> AllowedTypes =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            // 图片
            ["jpg"] = ["image/jpeg", "image/jpg", "image/pjpeg"],
            ["jpeg"] = ["image/jpeg", "image/jpg", "image/pjpeg"],
            ["png"] = ["image/png", "image/x-png"],
            ["gif"] = ["image/gif"],
            ["webp"] = ["image/webp"],
            ["bmp"] = ["image/bmp", "image/x-bmp", "image/x-ms-bmp"],
            ["svg"] = ["image/svg+xml"],
            ["ico"] = ["image/x-icon", "image/vnd.microsoft.icon"],
            ["avif"] = ["image/avif"],
            // 文档
            ["pdf"] = ["application/pdf", "application/x-pdf"],
            ["doc"] = ["application/msword"],
            ["docx"] = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
            ["xls"] = ["application/vnd.ms-excel", "application/msexcel"],
            ["xlsx"] = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
            ["ppt"] = ["application/vnd.ms-powerpoint", "application/mspowerpoint"],
            ["pptx"] = ["application/vnd.openxmlformats-officedocument.presentationml.presentation"],
            ["rtf"] = ["application/rtf", "text/rtf"],
            ["csv"] = ["text/csv", "application/csv", "text/plain"],
            ["txt"] = ["text/plain"],
            // 部分浏览器对 .md 发送空类型或 octet-stream，按文本类放行（存储扩展名仍为 md）
            ["md"] = ["text/markdown", "text/x-markdown", "text/plain", "application/octet-stream", ""],
        };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "png", "gif", "webp", "bmp", "svg", "ico", "avif"
    };

    /// <summary>可执行/脚本类扩展名：出现在双扩展名中间段时一律拒绝。</summary>
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "dll", "com", "scr", "bat", "cmd", "ps1", "sh", "bash", "zsh",
        "msi", "jar", "war", "class", "php", "phtml", "asp", "aspx", "ashx", "asmx",
        "jsp", "jspx", "cfm", "py", "rb", "pl", "cgi", "js", "mjs", "html", "htm",
        "shtml", "xhtml", "xml", "xsl", "svgz", "swf", "vbs", "wsf", "hta", "reg",
        "lnk", "url", "scf", "gadget", "application", "xap", "xbap", "config", "ini"
    };

    public static bool IsImageExtension(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && ImageExtensions.Contains(extension.Trim().TrimStart('.'));

    /// <summary>
    /// 校验上传文件名与 MIME 是否配对在白名单内。
    /// 拒绝：无扩展名、路径分隔符、尾随点/空格、危险或已知类型的双扩展名、
    /// 扩展名不在白名单、MIME 与扩展名不配对（伪装类型）。
    /// </summary>
    public static bool TryValidateUpload(string? fileName, string? contentType, bool imageOnly, out string error)
    {
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(fileName))
        {
            error = "文件名不能为空";
            return false;
        }

        // 只接受纯文件名，拒绝任何路径成分（防目录穿越式命名）
        if (fileName.IndexOfAny(['/', '\\', '\0']) >= 0)
        {
            error = "文件名不合法";
            return false;
        }

        // Windows 会吞掉尾随点/空格，"evil.jpg."、"evil.jpg " 之类一律拒绝
        if (fileName != fileName.Trim() || fileName.EndsWith('.'))
        {
            error = "文件名不合法";
            return false;
        }

        var segments = fileName.Split('.');
        if (segments.Length < 2 || string.IsNullOrWhiteSpace(segments[0]) || string.IsNullOrWhiteSpace(segments[^1]))
        {
            error = "文件缺少扩展名";
            return false;
        }

        // 双扩展名：中间段若是危险类型或已知文件类型（如 evil.php.jpg、a.jpg.png）一律拒绝；
        // 普通带点文件名（如 my.photo.jpg）中间段不是已知扩展名，不误杀。
        for (var i = 1; i < segments.Length - 1; i++)
        {
            var middle = segments[i].Trim();
            if (DangerousExtensions.Contains(middle) || AllowedTypes.ContainsKey(middle))
            {
                error = "不允许双扩展名文件";
                return false;
            }
        }

        var extension = segments[^1].Trim().ToLowerInvariant();
        if (!AllowedTypes.TryGetValue(extension, out var allowedMimes))
        {
            error = $"不支持的文件类型: .{extension}";
            return false;
        }

        if (imageOnly && !ImageExtensions.Contains(extension))
        {
            error = "只能上传图片文件";
            return false;
        }

        // MIME 归一化：去掉 ;charset= 等参数，小写比较
        var mime = (contentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        if (!allowedMimes.Contains(mime, StringComparer.OrdinalIgnoreCase))
        {
            error = "文件类型与扩展名不匹配";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 改名校验：展示名可无扩展名；若带扩展名，必须与原扩展名一致，
    /// 且不允许路径分隔符与危险双扩展名（防把图片改名成脚本类展示名）。
    /// </summary>
    public static bool TryValidateRename(string? newFileName, string? existingExtension, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(newFileName))
        {
            error = "文件名不能为空";
            return false;
        }

        if (newFileName.IndexOfAny(['/', '\\', '\0']) >= 0
            || newFileName != newFileName.Trim()
            || newFileName.EndsWith('.'))
        {
            error = "文件名不合法";
            return false;
        }

        var segments = newFileName.Split('.');
        for (var i = 1; i < segments.Length - 1; i++)
        {
            var middle = segments[i].Trim();
            if (DangerousExtensions.Contains(middle) || AllowedTypes.ContainsKey(middle))
            {
                error = "不允许双扩展名文件";
                return false;
            }
        }

        if (segments.Length >= 2 && !string.IsNullOrWhiteSpace(segments[^1]))
        {
            var extension = segments[^1].Trim().ToLowerInvariant();
            var existing = (existingExtension ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
            // jpg/jpeg 互为同类，允许互改；其余必须与原扩展名一致
            var sameKind = extension == existing
                || (extension is "jpg" or "jpeg" && existing is "jpg" or "jpeg");
            if (!sameKind)
            {
                error = "改名不能变更文件扩展名";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 存储桶名称白名单：单段目录名，仅字母/数字/下划线/连字符，长度 1-64（与 Bucket 列长一致），
    /// 拒绝 ..、斜杠、反斜杠与绝对路径，防桶路径穿越。
    /// </summary>
    public static bool IsValidBucket(string? bucket)
    {
        if (string.IsNullOrWhiteSpace(bucket) || bucket.Length > 64)
            return false;

        foreach (var c in bucket)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
                return false;
        }

        return true;
    }

    /// <summary>
    /// 管理员判定：与 Blog 服务 JwtClaimsPermissionChecker 一致，兼容多声明名
    /// （ClaimTypes.Role / role / roles），角色值 Admin（不区分大小写）。
    /// </summary>
    public static bool IsAdmin(ICurrentUser currentUser)
    {
        if (currentUser.IsInRole("Admin"))
            return true;

        var claims = currentUser.Claims ?? Enumerable.Empty<Claim>();
        return claims.Any(c =>
            (c.Type == ClaimTypes.Role || c.Type == "role" || c.Type == "roles")
            && string.Equals(c.Value, "Admin", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>是否所有者。Creator 为空（存量数据）时任何普通用户都不是所有者，仅 Admin 可改删。</summary>
    public static bool IsOwner(string? creator, ICurrentUser currentUser)
        => !string.IsNullOrWhiteSpace(creator)
           && !string.IsNullOrWhiteSpace(currentUser.Id)
           && string.Equals(creator.Trim(), currentUser.Id.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>可改/可删：所有者或管理员。</summary>
    public static bool CanModify(string? creator, ICurrentUser currentUser)
        => IsAdmin(currentUser) || IsOwner(creator, currentUser);

    /// <summary>可读详情：公开文件任意已登录用户可读；私有文件仅所有者/管理员。</summary>
    public static bool CanRead(bool isPublic, string? creator, ICurrentUser currentUser)
        => isPublic || CanModify(creator, currentUser);
}

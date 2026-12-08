using System;
using System.Text.RegularExpressions;
using UnityEngine.Networking;

namespace RoomTools.Features.Changelog;

// 打开菜单时查一次 Thunderstore 上的最新版本；失败或超时保持静默，不影响游戏。
internal sealed class ChangelogUpdateCheck
{
    private const string PackageUrl = "https://thunderstore.io/api/experimental/package/hongliyuu/RoomTools/";
    private const int TimeoutSeconds = 10;
    private static readonly Regex VersionPattern = new("\"version_number\"\\s*:\\s*\"([^\"]+)\"");
    private readonly string currentVersion;
    private bool requested;

    internal ChangelogUpdateCheck(string currentVersion) => this.currentVersion = currentVersion;

    internal string LatestVersion { get; private set; } = string.Empty;

    internal bool HasUpdate => LatestVersion.Length > 0 && ChangelogDocument.IsNewer(LatestVersion, currentVersion);

    internal void Request()
    {
        if (requested)
            return;
        requested = true;
        var request = UnityWebRequest.Get(PackageUrl);
        request.timeout = TimeoutSeconds;
        var operation = request.SendWebRequest();
        operation.completed += _ =>
        {
            if (request.result == UnityWebRequest.Result.Success)
                LatestVersion = Parse(request.downloadHandler.text);
            request.Dispose();
        };
    }

    // 响应里 latest 在最前，取第一个 version_number 即是可下载的最新版。
    private static string Parse(string body)
    {
        var match = VersionPattern.Match(body);
        if (!match.Success)
            return string.Empty;
        return match.Groups[1].Value;
    }
}

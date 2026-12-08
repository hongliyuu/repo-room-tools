using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RoomTools.Features.Changelog;

// 更新日志随程序集内嵌，更新插件即更新内容，不读取也不生成玩家目录下的文件。
// JsonUtility 在运行时加载的程序集里取不到字段，这里按固定结构解析这份 JSON。
internal sealed class ChangelogDocument
{
    private const string ResourceName = "RoomTools.Changelog.json";
    private readonly ChangelogEntry[] entries;

    internal ChangelogDocument(string currentVersion)
    {
        CurrentVersion = currentVersion;
        using var stream = typeof(ChangelogDocument).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource {ResourceName}.");
        using var reader = new StreamReader(stream);
        entries = ReadChangelog(reader.ReadToEnd());
    }

    internal string CurrentVersion { get; }

    internal ChangelogEntry[] Entries => entries;

    // 首次安装没有已读版本，不提示；玩家回退到旧版本时也不提示。
    internal static bool IsUnread(string seenVersion, string currentVersion) =>
        seenVersion.Length > 0 && IsNewer(currentVersion, seenVersion);

    // 按点分段的版本比较，候选版本高于参照版本时返回 true。
    internal static bool IsNewer(string candidate, string reference)
    {
        var left = Parts(candidate);
        var right = Parts(reference);
        if (left.Length == 0 || right.Length == 0)
            return false;
        for (int index = 0; index < left.Length; index++)
            if (left[index] != right[index])
                return left[index] > right[index];
        return false;
    }

    // 按点分段比较，缺段按 0 补齐；无法解析时返回空数组，不参与比较。
    private static int[] Parts(string value)
    {
        var parts = new int[4];
        int count = 0;
        foreach (string segment in value.Split('.'))
        {
            if (count == parts.Length || !int.TryParse(segment, out parts[count]))
                return Array.Empty<int>();
            count++;
        }
        if (count == 0)
            return Array.Empty<int>();
        return parts;
    }

    private static ChangelogEntry[] ReadChangelog(string json)
    {
        int index = 0;
        var entries = new List<ChangelogEntry>();
        Expect(json, ref index, '{');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length)
                break;
            if (json[index] == '}')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            string key = ReadString(json, ref index);
            Expect(json, ref index, ':');
            if (key == "entries")
                ReadEntries(json, ref index, entries);
            else
                SkipValue(json, ref index);
        }
        return entries.ToArray();
    }

    private static void ReadEntries(string json, ref int index, List<ChangelogEntry> entries)
    {
        Expect(json, ref index, '[');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == ']')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            entries.Add(ReadEntry(json, ref index));
        }
        Expect(json, ref index, ']');
    }

    private static ChangelogEntry ReadEntry(string json, ref int index)
    {
        var entry = new ChangelogEntry();
        var sections = new List<ChangelogSection>();
        Expect(json, ref index, '{');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == '}')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            string key = ReadString(json, ref index);
            Expect(json, ref index, ':');
            if (key == "version")
                entry.version = ReadString(json, ref index);
            else if (key == "date")
                entry.date = ReadString(json, ref index);
            else if (key == "sections")
                ReadSections(json, ref index, sections);
            else
                SkipValue(json, ref index);
        }
        Expect(json, ref index, '}');
        entry.sections = sections.ToArray();
        return entry;
    }

    private static void ReadSections(string json, ref int index, List<ChangelogSection> sections)
    {
        Expect(json, ref index, '[');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == ']')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            sections.Add(ReadSection(json, ref index));
        }
        Expect(json, ref index, ']');
    }

    private static ChangelogSection ReadSection(string json, ref int index)
    {
        var section = new ChangelogSection();
        var items = new List<ChangelogItem>();
        Expect(json, ref index, '{');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == '}')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            string key = ReadString(json, ref index);
            Expect(json, ref index, ':');
            if (key == "kind")
                section.kind = ReadString(json, ref index);
            else if (key == "items")
                ReadItems(json, ref index, items);
            else
                SkipValue(json, ref index);
        }
        Expect(json, ref index, '}');
        section.items = items.ToArray();
        return section;
    }

    private static void ReadItems(string json, ref int index, List<ChangelogItem> items)
    {
        Expect(json, ref index, '[');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == ']')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            items.Add(ReadItem(json, ref index));
        }
        Expect(json, ref index, ']');
    }

    private static ChangelogItem ReadItem(string json, ref int index)
    {
        var item = new ChangelogItem();
        Expect(json, ref index, '{');
        while (index < json.Length)
        {
            SkipSpace(json, ref index);
            if (index >= json.Length || json[index] == '}')
                break;
            if (json[index] == ',')
            {
                index++;
                continue;
            }

            string key = ReadString(json, ref index);
            Expect(json, ref index, ':');
            if (key == "zh")
                item.zh = ReadString(json, ref index);
            else if (key == "en")
                item.en = ReadString(json, ref index);
            else
                SkipValue(json, ref index);
        }
        Expect(json, ref index, '}');
        return item;
    }

    // 读带转义的 JSON 字符串，位置停在收尾引号之后。
    private static string ReadString(string json, ref int index)
    {
        SkipSpace(json, ref index);
        Expect(json, ref index, '"');
        var builder = new StringBuilder();
        while (index < json.Length)
        {
            char current = json[index++];
            if (current == '"')
                break;
            if (current != '\\')
            {
                builder.Append(current);
                continue;
            }

            char escape = json[index++];
            if (escape == 'n')
                builder.Append('\n');
            else if (escape == 't')
                builder.Append('\t');
            else if (escape == 'r')
                builder.Append('\r');
            else if (escape == 'u')
            {
                builder.Append((char)Convert.ToInt32(json.Substring(index, 4), 16));
                index += 4;
            }
            else
                builder.Append(escape);
        }
        return builder.ToString();
    }

    // 不认识的值整体跳过，方便以后给条目加备注字段而不改解析代码。
    private static void SkipValue(string json, ref int index)
    {
        SkipSpace(json, ref index);
        if (index >= json.Length)
            return;
        if (json[index] == '"')
        {
            ReadString(json, ref index);
            return;
        }
        if (json[index] == '{' || json[index] == '[')
        {
            char open = json[index];
            char close = open == '{' ? '}' : ']';
            int depth = 0;
            while (index < json.Length)
            {
                char current = json[index];
                if (current == '"')
                {
                    ReadString(json, ref index);
                    continue;
                }
                index++;
                if (current == open)
                    depth++;
                else if (current == close && --depth == 0)
                    return;
            }
            return;
        }

        while (index < json.Length && json[index] != ',' && json[index] != '}' && json[index] != ']')
            index++;
    }

    private static void Expect(string json, ref int index, char expected)
    {
        SkipSpace(json, ref index);
        if (index >= json.Length || json[index] != expected)
            throw new FormatException($"Changelog JSON: expected '{expected}' at offset {index}.");
        index++;
    }

    private static void SkipSpace(string json, ref int index)
    {
        while (index < json.Length && char.IsWhiteSpace(json[index]))
            index++;
    }
}

internal sealed class ChangelogEntry
{
    internal string version = string.Empty;
    internal string date = string.Empty;
    internal ChangelogSection[] sections = Array.Empty<ChangelogSection>();
}

internal sealed class ChangelogSection
{
    internal string kind = string.Empty;
    internal ChangelogItem[] items = Array.Empty<ChangelogItem>();
}

internal sealed class ChangelogItem
{
    internal string zh = string.Empty;
    internal string en = string.Empty;
}

using PathPop.Core;
using Xunit;

namespace PathPop.Tests;

public sealed class PathExtractorTests
{
    private const string Home = @"C:\Users\pathpop-test";

    private static void ExpectSuccess(string input, string expected, params string[] alsoExisting)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { expected };
        foreach (var item in alsoExisting) existing.Add(item);

        var result = PathExtractor.Extract(input, Home, existing.Contains);
        Assert.True(result.IsSuccess, $"Expected success for '{input}', got {result.FailureKind}");
        Assert.Equal(expected, result.Path);
    }

    private static void ExpectConfirmation(string input, string expected, params string[] alsoExisting)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { expected };
        foreach (var item in alsoExisting) existing.Add(item);

        var result = PathExtractor.Extract(input, Home, existing.Contains);
        Assert.False(result.IsSuccess);
        Assert.Equal(PathExtractFailureKind.ConfirmationRequired, result.FailureKind);
        Assert.Equal(existing.Count, result.Candidates.Count);
        Assert.All(existing, p => Assert.Contains(p, result.Candidates, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExtractsDirectWindowsPaths()
    {
        const string file = @"C:\Users\pathpop-test\我的文档\项目 说明.txt";
        const string bat = @"C:\Users\24610\.gemini\antigravity\scratch\Antigravity-Chinese-Localization\一键更新汉化.bat";
        const string source = @"D:\Code\PathPop\Program.cs";

        ExpectSuccess(source, source);
        ExpectSuccess("d:/Code/PathPop/Program.cs", source);
        ExpectSuccess(file, file);
        ExpectSuccess(bat, bat);
        ExpectSuccess($" \r\n\t{file}\r\n ", file);
        ExpectSuccess(@"~\我的文档\项目 说明.txt", file);
        ExpectSuccess(@"~/我的文档/项目 说明.txt", file);
        ExpectSuccess(@"~\", Home);
        ExpectSuccess(@"%USERPROFILE%\我的文档\项目 说明.txt", file);
        ExpectSuccess(@"%userprofile%/我的文档/项目 说明.txt", file);
        ExpectSuccess(@"C:\", @"C:\");
        ExpectSuccess(@"\\wsl$\Ubuntu\home\dev\app.ts", @"\\wsl$\Ubuntu\home\dev\app.ts");
        ExpectSuccess(@"\\wsl.localhost\Ubuntu-22.04\home\dev\notes.md", @"\\wsl.localhost\Ubuntu-22.04\home\dev\notes.md");
    }

    [Fact]
    public void ExtractsFileUrlsAndDecodesOnce()
    {
        const string file = @"C:\Users\pathpop-test\我的文档\项目 说明.txt";
        ExpectSuccess("file:///C:/Users/pathpop-test/%E6%88%91%E7%9A%84%E6%96%87%E6%A1%A3/%E9%A1%B9%E7%9B%AE%20%E8%AF%B4%E6%98%8E.txt", file);
        ExpectSuccess("file://localhost/C:/Users/pathpop-test/我的文档/项目%20说明.txt", file);
        ExpectSuccess("file:///C:/tmp/a%2520b.txt", @"C:\tmp\a%20b.txt");
        ExpectSuccess("file:///C:/tmp/a%23b%3Fc.txt", @"C:\tmp\a#b?c.txt");
    }

    [Fact]
    public void ExtractsWrappedPathsDirectly()
    {
        const string file = @"C:\Users\pathpop-test\我的文档\项目 说明.txt";
        ExpectSuccess($"\"{file}\"", file);
        ExpectSuccess($"'{file}'", file);
        ExpectSuccess($"`{file}`", file);
        ExpectSuccess($"({file})", file);
        ExpectSuccess($"[{file}]", file);
        ExpectSuccess($"{{{file}}}", file);
        ExpectSuccess($"<{file}>", file);
        ExpectSuccess($"【{file}】", file);
        ExpectSuccess($"“{file}”", file);
        ExpectSuccess($"(`{file}`)", file);
        ExpectSuccess(@"C:\tmp\report (final).txt", @"C:\tmp\report (final).txt");
        ExpectSuccess(@"C:\tmp\it's mine.txt", @"C:\tmp\it's mine.txt");
    }

    [Fact]
    public void RequiresConfirmationForLineSuffixesAndEmbeddedSentences()
    {
        const string file = @"C:\Users\pathpop-test\我的文档\项目 说明.txt";
        const string source = @"C:\Code\file.cs";

        ExpectConfirmation($"{source}:12", source);
        ExpectConfirmation($"{source}:12:3", source);
        ExpectConfirmation($"{source}(12)", source);
        ExpectConfirmation($"{source}(12,3)", source);
        ExpectConfirmation($"\"{source}\":12:3", source);
        ExpectConfirmation($"\"{source}:12:3\"", source);
        ExpectConfirmation("file:///C:/Code/file.cs:12:3", source);

        ExpectConfirmation($"请定位 {file} 谢谢", file);
        ExpectConfirmation($"文件路径：{file}，请查看。", file);
        ExpectConfirmation($"找到文件：\"{file}\"，然后继续", file);
        ExpectConfirmation($"编译失败\r\n{source}:12:3\r\n请检查", source);
        ExpectConfirmation($"候选 C:\\missing\\no.txt 或 {source}", source);
        ExpectConfirmation($"查看 {source}.", source);
        ExpectConfirmation(@"源 C:\tmp\a.txt 目标 C:\tmp\longer.txt", @"C:\tmp\a.txt", @"C:\tmp\longer.txt");
        ExpectConfirmation("C:\\tmp\\a.txt\nC:\\tmp\\longer.txt", @"C:\tmp\a.txt", @"C:\tmp\longer.txt");
    }

    [Fact]
    public void NeverShortensMissingExactPathToSiblingOrParent()
    {
        foreach (var input in new[]
        {
            @"C:\tmp\report final.pdf",
            "\"C:\\tmp\\report final.pdf\"",
            @"C:\tmp\report!",
            @"C:\tmp\report.",
            "file:///C:/tmp/report%20final.pdf"
        })
        {
            var checkedPaths = new List<string>();
            var result = PathExtractor.Extract(input, Home, p =>
            {
                checkedPaths.Add(p);
                return string.Equals(p, @"C:\tmp\report", StringComparison.OrdinalIgnoreCase);
            });

            Assert.Equal(PathExtractFailureKind.PathsDoNotExist, result.FailureKind);
            Assert.DoesNotContain(@"C:\tmp\report", checkedPaths, StringComparer.OrdinalIgnoreCase);
        }

        var parentOnly = PathExtractor.Extract(
            @"C:\existing\missing.txt",
            Home,
            p => string.Equals(p, @"C:\existing", StringComparison.OrdinalIgnoreCase));
        Assert.False(parentOnly.IsSuccess);
        Assert.Equal(PathExtractFailureKind.PathsDoNotExist, parentOnly.FailureKind);
    }

    [Fact]
    public void RejectsEmptyNonLocalAndUnsupportedInputs()
    {
        var empty = PathExtractor.Extract(" \r\n\t ", Home, _ => true);
        Assert.Equal(PathExtractFailureKind.EmptyText, empty.FailureKind);

        foreach (var input in new[]
        {
            "普通文字",
            "relative\\file.cs",
            "一键更新汉化.bat",
            "https://example.com/file",
            "file://remote-server/share/file.txt",
            "file:///C:/tmp/path?query=1",
            "file:///C:/tmp/path#fragment",
            @"\\remote-server\share\file.txt"
        })
        {
            var result = PathExtractor.Extract(input, Home, _ => true);
            Assert.Equal(PathExtractFailureKind.NoPathFound, result.FailureKind);
        }
    }

    [Fact]
    public void ValidatesRevealUrlsStrictly()
    {
        const string file = @"C:\Users\pathpop-test\我的文档\一键更新汉化.bat";
        const string source = @"C:\tmp\source.cs";

        static string MakeUrl(string path) => $"pathpop://reveal?path={Uri.EscapeDataString(path)}";

        foreach (var raw in new[]
        {
            file,
            @"~\我的文档\一键更新汉化.bat",
            @"%USERPROFILE%\我的文档\一键更新汉化.bat",
            "file:///C:/Users/pathpop-test/%E6%88%91%E7%9A%84%E6%96%87%E6%A1%A3/%E4%B8%80%E9%94%AE%E6%9B%B4%E6%96%B0%E6%B1%89%E5%8C%96.bat"
        })
        {
            var res = PathExtractor.ExtractFromRevealUrl(
                MakeUrl(raw),
                Home,
                p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase));
            Assert.True(res.IsSuccess, $"Failed for {raw}");
            Assert.Equal(file, res.Path);
        }

        // Line suffix in reveal URL requires confirmation
        var withLine = PathExtractor.ExtractFromRevealUrl(
            MakeUrl(source + ":12:3"),
            Home,
            p => string.Equals(p, source, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PathExtractFailureKind.ConfirmationRequired, withLine.FailureKind);
        Assert.Equal([source], withLine.Candidates);

        // Reveal URL never searches for embedded candidates
        var embedded = PathExtractor.ExtractFromRevealUrl(
            MakeUrl(@"C:\missing " + source),
            Home,
            p => string.Equals(p, source, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(PathExtractFailureKind.PathsDoNotExist, embedded.FailureKind);

        // Invalid reveal URLs rejected
        foreach (var badUrl in new[]
        {
            "https://reveal?path=C:\\tmp\\source.cs",
            "pathpop://open?path=C:\\tmp\\source.cs",
            "pathpop://reveal/extra?path=C:\\tmp\\source.cs",
            "pathpop://reveal?path=%FF",
            "pathpop://reveal?path=C:\\tmp\\source.cs#frag",
            "pathpop://reveal",
            "pathpop://reveal?path=C:\\a.txt&path=C:\\b.txt",
            MakeUrl("relative.txt"),
            MakeUrl(@"\\remote-server\share\a.txt"),
            MakeUrl("file://remote/C:/a.txt"),
            MakeUrl(source + "\n")
        })
        {
            var res = PathExtractor.ExtractFromRevealUrl(badUrl, Home, _ => true);
            Assert.Equal(PathExtractFailureKind.NoPathFound, res.FailureKind);
        }
    }
}

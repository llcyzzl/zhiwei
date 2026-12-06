using Zhiwei.Core.Actions;
using Zhiwei.Core.Recognition;

namespace Zhiwei.Core.Tests.Actions;

public sealed class SelectionActionPlannerTests
{
    [Fact]
    public void Plan_HttpLink_ProducesOpenUrlAction()
    {
        var plan = CreatePlanner().Plan("https://example.com/path?q=1");

        Assert.True(plan.Recognition.HasMatches);
        Assert.True(plan.HasShellAction);
        var action = Assert.IsType<ShellAction>(plan.ShellAction);
        Assert.Equal(ShellActionKind.OpenUrl, action.Kind);
        Assert.Equal("https://example.com/path?q=1", action.Target);
        Assert.Equal("example.com", plan.TargetDisplayText);
    }

    [Fact]
    public void Plan_WwwLink_CompletesHttpsScheme()
    {
        var plan = CreatePlanner().Plan("www.example.com/a");

        var action = Assert.IsType<ShellAction>(plan.ShellAction);
        Assert.Equal(ShellActionKind.OpenUrl, action.Kind);
        Assert.Equal("https://www.example.com/a", action.Target);
    }

    [Theory]
    [InlineData("C:\\Tools\\setup.exe")]
    [InlineData("C:\\Tools\\build.cmd")]
    [InlineData("C:\\Tools\\install.bat")]
    [InlineData("C:\\Tools\\run.ps1")]
    [InlineData("C:\\Tools\\package.msi")]
    [InlineData("C:\\Users\\me\\Desktop\\app.lnk")]
    public void Plan_ExecutableFile_RevealsAndNeverRuns(string path)
    {
        var probe = new FakePathProbe();
        probe.Files.Add(path);
        var launcher = new RecordingLauncher();

        var plan = CreatePlanner(probe).Plan(path);
        var action = Assert.IsType<ShellAction>(plan.ShellAction);
        Assert.Equal(ShellActionKind.RevealPath, action.Kind);
        Assert.Equal(path, action.Target);

        // 执行层拿到的只能是「定位」，不会变成「打开/运行」。
        Assert.True(launcher.Launch(action).Success);
        Assert.Equal(ShellActionKind.RevealPath, Assert.Single(launcher.Actions).Kind);
    }

    [Theory]
    [InlineData("C:\\Docs\\report.docx")]
    [InlineData("C:\\Docs\\notes.txt")]
    [InlineData("C:\\Docs\\archive.zip")]
    public void Plan_NormalFile_OpensPath(string path)
    {
        var probe = new FakePathProbe();
        probe.Files.Add(path);

        var plan = CreatePlanner(probe).Plan(path);
        var action = Assert.IsType<ShellAction>(plan.ShellAction);
        Assert.Equal(ShellActionKind.OpenPath, action.Kind);
        Assert.Equal(path, action.Target);
    }

    [Fact]
    public void Plan_ExistingDirectory_OpensPath()
    {
        var probe = new FakePathProbe();
        probe.Directories.Add("C:\\Projects");

        var plan = CreatePlanner(probe).Plan("C:\\Projects");
        var action = Assert.IsType<ShellAction>(plan.ShellAction);
        Assert.Equal(ShellActionKind.OpenPath, action.Kind);
        Assert.Equal("C:\\Projects", action.Target);
    }

    [Fact]
    public void Plan_MissingPath_ProducesNoActionAndNeverInvokesLauncher()
    {
        var probe = new FakePathProbe();
        var launcher = new RecordingLauncher();

        var plan = CreatePlanner(probe).Plan("C:\\missing\\report.docx");

        // 仍识别到路径，但存在性校验失败：按 D-032 不产生动作、不显示按钮。
        Assert.True(plan.Recognition.HasMatches);
        Assert.False(plan.HasShellAction);
        Assert.Null(plan.ShellAction);

        if (plan.ShellAction is { } action)
        {
            launcher.Launch(action);
        }

        Assert.Empty(launcher.Actions);
    }

    [Fact]
    public void Plan_PlainText_HasNoShellAction()
    {
        var plan = CreatePlanner().Plan("今天天气不错，适合读书。");

        Assert.False(plan.HasShellAction);
        Assert.Null(plan.TargetDisplayText);
    }

    [Fact]
    public void Plan_UnsafeProtocolLink_ProducesNoAction()
    {
        const string payload = "file:///C:/Windows/win.ini";
        var match = new LinkMatch(
            payload,
            payload,
            new Uri(payload),
            "C:",
            LinkForm.Absolute);
        var engine = new StubRecognitionEngine(RecognitionResult.Empty with { Matches = [match] });

        var plan = new SelectionActionPlanner(engine, new FakePathProbe()).Plan(payload);

        // 识别器可能匹配到非 http(s) 文本；规划层必须拒绝，执行层还有二次校验。
        Assert.True(plan.Recognition.HasMatches);
        Assert.False(plan.HasShellAction);
    }

    [Fact]
    public void Plan_EnvironmentVariablePath_IsExpandedBeforeExecution()
    {
        const string variable = "ZHIWEI_TEST_ACTION_DIR";
        const string value = "C:\\Temp\\zhiwei-actions";
        var probe = new FakePathProbe();
        probe.Directories.Add(value);
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, value);

        try
        {
            var plan = CreatePlanner(probe).Plan($"%{variable}%");
            var action = Assert.IsType<ShellAction>(plan.ShellAction);
            Assert.Equal(ShellActionKind.OpenPath, action.Kind);
            Assert.Equal(value, action.Target);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    private static SelectionActionPlanner CreatePlanner(FakePathProbe? probe = null) =>
        new(recognizer: null, probe ?? new FakePathProbe());

    private sealed class FakePathProbe : IPathProbe
    {
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path) => Files.Contains(path);

        public bool DirectoryExists(string path) => Directories.Contains(path);
    }

    private sealed class RecordingLauncher : IShellLauncher
    {
        public List<ShellAction> Actions { get; } = [];

        public ShellLaunchResult Launch(ShellAction action)
        {
            Actions.Add(action);
            return ShellLaunchResult.Ok;
        }
    }

    private sealed class StubRecognitionEngine(RecognitionResult result) : IRecognitionEngine
    {
        public RecognitionResult Recognize(string? text) => result;
    }
}

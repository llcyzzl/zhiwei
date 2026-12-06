using Zhiwei.Core.Actions;

namespace Zhiwei.Core.Tests.Actions;

public sealed class ExecutableFileTypesTests
{
    [Theory]
    [InlineData("C:\\Tools\\setup.exe")]
    [InlineData("C:\\Tools\\SETUP.EXE")]
    [InlineData("C:\\Tools\\build.bat")]
    [InlineData("C:\\Tools\\build.CMD")]
    [InlineData("C:\\Tools\\deploy.ps1")]
    [InlineData("C:\\Tools\\package.msi")]
    [InlineData("C:\\Users\\me\\Desktop\\app.lnk")]
    [InlineData("\\\\server\\share\\run.exe")]
    public void IsPotentiallyRunnable_DangerousExtensions_ReturnsTrue(string path)
    {
        Assert.True(ExecutableFileTypes.IsPotentiallyRunnable(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\Docs\\report.docx")]
    [InlineData("C:\\Docs\\report")]
    [InlineData("C:\\Docs\\report.")]
    [InlineData("C:\\dir.exe\\readme.txt")]
    [InlineData("C:\\Docs\\backup.exe.txt")]
    [InlineData("C:\\Docs\\no-extension")]
    public void IsPotentiallyRunnable_NormalFiles_ReturnsFalse(string? path)
    {
        Assert.False(ExecutableFileTypes.IsPotentiallyRunnable(path));
    }
}

using Xunit;

namespace ToolsManagement.Installer.Tests.ProgramArchives;

public sealed class ProgramArchiveNameTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void GetPrefix_WithoutSpaEnvMode_HasOnlyTheProjectAndTheRuntime(string? spaEnvMode)
    {
        // Act
        string result = ProgramArchiveName.GetPrefix("MyApp", "linux-x64", spaEnvMode);

        // Assert
        Assert.Equal("MyApp-linux-x64-", result);
    }

    [Fact]
    public void GetPrefix_WithSpaEnvMode_AddsTheTrimmedMode()
    {
        // Act
        string result = ProgramArchiveName.GetPrefix("MyApp", "win-x64", " dev ");

        // Assert
        Assert.Equal("MyApp-win-x64-dev-", result);
    }
}

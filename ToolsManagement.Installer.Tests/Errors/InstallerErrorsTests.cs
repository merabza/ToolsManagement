using SystemTools.SharedKernel;
using ToolsManagement.Installer.Errors;
using Xunit;

namespace ToolsManagement.Installer.Tests.Errors;

public sealed class InstallerErrorsTests
{
    [Fact]
    public void LatestVersionAlreadyInstalled_WhenCreated_NamesTheProjectAndTheVersion()
    {
        // Act
        Error result = InstallerErrors.LatestVersionAlreadyInstalled("MyApp", "Prod", "1.2.3.4");

        // Assert
        Assert.Equal("LatestVersionAlreadyInstalled", result.Code);
        Assert.Equal("The latest version 1.2.3.4 of MyApp/Prod is already installed", result.Description);
    }

    [Fact]
    public void IsLatestVersionAlreadyInstalled_ForTheErrorItself_ReturnsTrue()
    {
        // Act
        bool result =
            InstallerErrors.IsLatestVersionAlreadyInstalled(
                InstallerErrors.LatestVersionAlreadyInstalled("A", "B", "1"));

        // Assert
        Assert.True(result);
    }

    //კლიენტი WebAgent-ის პასუხიდან შეცდომას კოდით აღადგენს, ამიტომ ტიპი და აღწერა მნიშვნელობას არ ცვლის
    [Fact]
    public void IsLatestVersionAlreadyInstalled_ForAnErrorWithTheSameCode_ReturnsTrue()
    {
        // Act
        bool result = InstallerErrors.IsLatestVersionAlreadyInstalled(
            Error.Failure("LatestVersionAlreadyInstalled", "from the server"));

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsLatestVersionAlreadyInstalled_ForAValidationErrorThatHoldsIt_ReturnsTrue()
    {
        // Arrange
        var error = new ValidationError([
            InstallerErrors.CannotUpdateSelf, InstallerErrors.LatestVersionAlreadyInstalled("A", "B", "1")
        ]);

        // Act
        bool result = InstallerErrors.IsLatestVersionAlreadyInstalled(error);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsLatestVersionAlreadyInstalled_ForAnotherError_ReturnsFalse()
    {
        // Act
        bool result = InstallerErrors.IsLatestVersionAlreadyInstalled(InstallerErrors.CannotUpdateSelf);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsLatestVersionAlreadyInstalled_ForAValidationErrorWithoutIt_ReturnsFalse()
    {
        // Act
        bool result =
            InstallerErrors.IsLatestVersionAlreadyInstalled(new ValidationError([InstallerErrors.CannotUpdateSelf]));

        // Assert
        Assert.False(result);
    }
}

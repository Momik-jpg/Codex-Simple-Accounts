using System.Reflection;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class AccountNamePresentationTests
{
    [Fact]
    public void WindowsFormsDefaultsWouldTreatPartOfTheAccountNameAsAnAccessKey()
    {
        using var original = new Label { Text = "R&D" };

        Assert.True(original.UseMnemonic);
        Assert.True(Control.IsMnemonic('D', original.Text));
    }

    [Theory]
    [InlineData("R&D")]
    [InlineData("A&&B")]
    [InlineData("Konto 2")]
    public void AccountCardDisplaysAccountNamesWithoutActivatingMnemonics(string displayName)
    {
        using var label = CreateControl<Label>(typeof(AccountManagerForm), "CreateAccountNameLabel", displayName);

        Assert.Equal(displayName, label.Text);
        Assert.False(label.UseMnemonic);
    }

    [Theory]
    [InlineData("R&D", "R&&D", 'D')]
    [InlineData("A&&B", "A&&&&B", 'B')]
    [InlineData("Konto 2", "Konto 2", 'K')]
    public void TrayPreservesLiteralAmpersandsAndTheSpokenName(string displayName, string expected, char key)
    {
        string status = " · Angemeldet";
        using var item = CreateControl<ToolStripMenuItem>(
            typeof(TrayApplicationContext), "CreateLiteralAccountMenuItem", displayName + status);

        Assert.Equal(expected + status, item.Text);
        Assert.Equal(displayName + status, item.AccessibilityObject.Name);
        Assert.False(Control.IsMnemonic(key, item.Text));
    }

    private static T CreateControl<T>(Type owner, string methodName, string text) where T : IDisposable
    {
        MethodInfo method = owner.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Missing UI factory: {methodName}");
        return (T)method.Invoke(null, [text])!;
    }
}

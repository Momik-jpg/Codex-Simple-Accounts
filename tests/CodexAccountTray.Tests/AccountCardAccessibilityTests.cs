using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class AccountCardAccessibilityTests
{
    [Fact]
    public void RefreshedProfileKeepsItsVisibleAndAccessibleAccountLabelsInSync()
    {
        ExceptionDispatchInfo? failure = null;
        var uiThread = new Thread(() =>
        {
            try
            {
                VerifyAccountCard();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        }) { IsBackground = true };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        Assert.True(uiThread.Join(TimeSpan.FromSeconds(15)), "Synthetic UI fixture did not finish.");
        failure?.Throw();
    }

    private static void VerifyAccountCard()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"codex-card-fixture-{Guid.NewGuid():N}");
        try
        {
            var paths = new AppPaths(directory);
            var store = new AccountStore(paths);
            var command = new CodexCommand("fixture-never-started", []);
            var process = new CodexProcessManager(paths, store, command, directory);
            using var monitor = new LimitMonitor(paths, store, new CodexProtocolClient(command), process,
                TimeSpan.FromHours(1), autoSwitchEnabled: () => false);
            store.Save(1, DisplayMetadata("Fiktiver Ausgangsname"));
            using var form = new AccountManagerForm(store, new AccountLoginService(paths, store, command),
                process, monitor, new AppSettingsStore(paths), SystemIcons.Application);
            var actions = Descendants(form).OfType<RoundedButton>()
                .Where(button => button.AccessibleName?.StartsWith("Fiktiver Ausgangsname", StringComparison.Ordinal) == true)
                .ToArray();
            Assert.Equal(3, actions.Length);

            // Change only locally staged display metadata, not the slot or the controls.
            store.Save(1, DisplayMetadata("Fiktiver neuer Name"));
            form.RefreshView();

            var current = Descendants(form).ToArray();
            Assert.Contains(current.OfType<Label>(), label => label.Text == "Fiktiver neuer Name");
            Assert.All(actions, button =>
            {
                Assert.Contains(button, current);
                Assert.StartsWith("Fiktiver neuer Name", button.AccessibleName);
                Assert.DoesNotContain("Fiktiver Ausgangsname", button.AccessibleName);
            });
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static byte[] DisplayMetadata(string label) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            tokens = new { id_token = "." + Convert.ToBase64String(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new { name = label }))) + "." }
        });
}

using System.Reflection;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class TaskRouterFormResultTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public Task FailedOrCancelledLaunchShowsItsOwnReportAndNoPreviousRunFolder(
        bool cancel, bool settingsFail) => RunOnStaAsync(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), $"router-form-{Guid.NewGuid():N}");
        string previous = Directory.CreateDirectory(Path.Combine(root, "previous")).FullName;
        try
        {
            string runs = Path.Combine(root, "runs");
            var launcher = new TaskRouterLauncher(
                new CodexCommand(Path.Combine(root, "unused.exe"), []),
                routerDirectory: Path.Combine(root, "intentionally-missing-router"),
                runsDirectory: runs);
            var activity = new TaskRouterActivity();
            using var form = new TaskRouterForm(
                launcher,
                () => cancel ? throw new OperationCanceledException() : Path.Combine(root, "test-profile"),
                activity,
                () => null,
                initialProjectDirectory: root,
                rememberProject: _ =>
                {
                    if (settingsFail) throw new IOException("Fiktiver Schreibfehler beim Projektordner.");
                },
                rememberPreferences: _ =>
                {
                    if (settingsFail) throw new IOException("Fiktiver Schreibfehler bei den Einstellungen.");
                });

            // Model a completed previous run without starting any subprocess or loading a profile.
            Field("_lastRun").SetValue(form, previous);
            var logs = (Control)Field("_logs").GetValue(form)!;
            logs.Enabled = true;
            ((TextBox)Field("_task").GetValue(form)!).Text = "Nur ein fiktiver Testauftrag.";
            var launch = (Task)typeof(TaskRouterForm)
                .GetMethod("LaunchAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [false])!;
            Assert.True(launch.IsCompleted, "The fixture must finish before starting a process.");
            launch.GetAwaiter().GetResult();

            string report = ((TextBox)Field("_report").GetValue(form)!).Text;
            Assert.StartsWith(cancel ? "Abgebrochen." : "Fehler:", report);
            if (settingsFail)
            {
                Assert.Contains("Projektordner konnte nicht gespeichert werden:", report);
                Assert.Contains("Router-Einstellungen konnten nicht gespeichert werden:", report);
            }
            else
            {
                Assert.DoesNotContain("Hinweis:", report);
            }

            Assert.False(logs.Enabled);
            Assert.Null(Field("_lastRun").GetValue(form));
            Assert.True(Directory.Exists(previous));
            Assert.False(Directory.Exists(runs));
            Assert.False(activity.IsBusy);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    });

    private static FieldInfo Field(string name) => typeof(TaskRouterForm)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static Task RunOnStaAsync(Action run)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                run();
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}

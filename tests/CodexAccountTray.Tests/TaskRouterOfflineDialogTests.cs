using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class TaskRouterOfflineDialogTests
{
    [Fact]
    public void MissingRouterFilesReleaseTheLockAndLeaveTheDialogReadyForRetry()
    {
        ExceptionDispatchInfo? failure = null;
        var uiThread = new Thread(() =>
        {
            try
            {
                VerifyRetryAfterMissingRouterFiles();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        }) { IsBackground = true };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        Assert.True(uiThread.Join(TimeSpan.FromSeconds(15)), "Offline router dialog did not finish.");
        failure?.Throw();
    }

    private static void VerifyRetryAfterMissingRouterFiles()
    {
        var root = Directory.CreateTempSubdirectory("codex-router-offline-");
        try
        {
            var project = root.CreateSubdirectory("project");
            var emptyRouter = root.CreateSubdirectory("router");
            var emptyCodexHome = root.CreateSubdirectory("codex-home");
            var activity = new TaskRouterActivity();
            var launcher = new TaskRouterLauncher(
                new CodexCommand(Path.Combine(root.FullName, "never-run.exe"), []),
                routerDirectory: emptyRouter.FullName,
                runsDirectory: Path.Combine(project.FullName, "runs"));

            var launchAttempts = new List<bool>();
            using var form = new TaskRouterForm(launcher, () =>
            {
                launchAttempts.Add(activity.IsActive);
                return emptyCodexHome.FullName;
            }, activity, () => null, initialProjectDirectory: project.FullName);
            GetControl<TextBox>(form, "_task").Text = "Ein fiktives Projekt anzeigen.";

            ExceptionDispatchInfo? failure = null;
            using var watchdog = new System.Windows.Forms.Timer { Interval = 5000 };
            watchdog.Tick += (_, _) =>
            {
                watchdog.Stop();
                failure ??= ExceptionDispatchInfo.Capture(new TimeoutException("Router dialog did not close."));
                form.Close();
            };
            form.Shown += (_, _) => form.BeginInvoke((Action)(() =>
            {
                try
                {
                    var assess = GetControl<Button>(form, "_plan");
                    var launch = GetControl<Button>(form, "_run");
                    var report = GetControl<TextBox>(form, "_report");
                    Assert.False(GetControl<CheckBox>(form, "_write").Checked);

                    foreach (var action in new[] { assess, launch })
                    {
                        Assert.True(action.Enabled);
                        action.PerformClick();
                        Assert.Contains("TaskRouter-Dateien fehlen", report.Text);
                        Assert.False(activity.IsBusy);
                        Assert.True(assess.Enabled);
                        Assert.True(launch.Enabled);
                        Assert.False(GetControl<Button>(form, "_cancel").Enabled);
                    }

                    form.CancelButton!.PerformClick();
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                    form.Close();
                }
            }));
            watchdog.Start();
            form.ShowDialog();
            failure?.Throw();
            Assert.False(form.Visible);

            Assert.Equal([true, true], launchAttempts);
            Assert.Empty(project.EnumerateFileSystemInfos());
            Assert.Empty(emptyCodexHome.EnumerateFileSystemInfos());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static T GetControl<T>(TaskRouterForm form, string name) where T : Control =>
        (T)(typeof(TaskRouterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(form)
            ?? throw new InvalidOperationException($"Missing dialog control: {name}"));
}

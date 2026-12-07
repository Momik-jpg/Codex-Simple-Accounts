using CodexAccountTray;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class TaskRouterOfflineDialogTests
{
    [Fact]
    public void ModalDialogReportsMissingRouterFilesAndAllowsRetryWithoutStartingCodex()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var fixture = new TemporaryFolders();
                var activity = new TaskRouterActivity();
                // The empty router directory fails before Python or Codex can be resolved.
                var launcher = new TaskRouterLauncher(
                    new CodexCommand(Path.Combine(fixture.Project, "never-run.exe"), []),
                    routerDirectory: fixture.Router, runsDirectory: Path.Combine(fixture.Project, "runs"));
                int catalogAttempts = 0;
                using var form = new TaskRouterForm(launcher, () =>
                {
                    catalogAttempts++;
                    return fixture.CodexHome;
                }, activity, () => null, initialProjectDirectory: fixture.Project);

                Field<TextBox>(form, "_task").Text = "Nur ein fiktives Testprojekt anzeigen.";
                using var watchdog = new System.Windows.Forms.Timer { Interval = 5000 };
                watchdog.Tick += (_, _) =>
                {
                    watchdog.Stop();
                    failure ??= new TimeoutException("Offline modal preflight did not close.");
                    form.Close();
                };
                form.Shown += (_, _) => form.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        var report = Field<TextBox>(form, "_report");
                        var plan = Field<Button>(form, "_plan");
                        var run = Field<Button>(form, "_run");
                        var retry = Field<Button>(form, "_refreshModels");
                        var close = Field<Button>(form, "_close");
                        Assert.Equal(fixture.Project, Field<TextBox>(form, "_project").Text);
                        Assert.Contains("Modellkatalog nicht verfügbar", report.Text);
                        Assert.Contains("TaskRouter-Dateien fehlen", report.Text);
                        Assert.Equal(1, catalogAttempts);
                        Assert.False(plan.Enabled);
                        Assert.False(run.Enabled);
                        Assert.False(Field<CheckBox>(form, "_write").Checked);
                        Assert.True(retry.Enabled);
                        Assert.True(close.Enabled);

                        retry.PerformClick();
                        Assert.Equal(2, catalogAttempts);
                        Assert.Contains("TaskRouter-Dateien fehlen", report.Text);
                        Assert.False(plan.Enabled);
                        Assert.False(run.Enabled);
                        Assert.False(activity.IsBusy);

                        close.PerformClick();
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                        form.Close();
                    }
                }));
                watchdog.Start();
                form.ShowDialog();
                watchdog.Stop();
                Assert.False(form.Visible);
                Assert.Equal(2, catalogAttempts);
                Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.CodexHome));
                Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Project));
            }
            catch (Exception exception)
            {
                failure ??= exception;
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Offline modal preflight timed out.");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static T Field<T>(TaskRouterForm form, string name) where T : Control =>
        (T)(typeof(TaskRouterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(form)
            ?? throw new InvalidOperationException($"Missing dialog control: {name}"));

    private sealed class TemporaryFolders : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("codex-router-offline-").FullName;

        public TemporaryFolders()
        {
            try
            {
                Project = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
                Router = Directory.CreateDirectory(Path.Combine(_root, "router")).FullName;
                CodexHome = Directory.CreateDirectory(Path.Combine(_root, "codex-home")).FullName;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Project { get; }
        public string Router { get; }
        public string CodexHome { get; }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}

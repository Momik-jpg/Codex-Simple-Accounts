using System.Drawing;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows.Forms;
using CodexAccountTray;
using Xunit;

namespace CodexAccountTray.Tests;

public sealed class CompactAccountWindowTests
{
    [Fact]
    public void AccountWindowCanFitOnA768PixelScreenWithTaskbar()
    {
        OnSta(() =>
        {
            string root = Path.Combine(Path.GetTempPath(), "codex-compact-fixture-" + Guid.NewGuid().ToString("N"));
            try
            {
                var paths = new AppPaths(root);
                var store = new AccountStore(paths);
                File.WriteAllText(Path.Combine(root, "settings.json"), JsonSerializer.Serialize(new AppSettings(root)));
                var process = new InactiveProcess(root);
                using var monitor = new LimitMonitor(paths, store, new NeverReadLimits(), process, TimeSpan.FromMinutes(1));
                using var form = new AccountManagerForm(
                    store,
                    new AccountLoginService(paths, store, new CodexCommand("unused-test-command", [])),
                    process,
                    monitor,
                    new AppSettingsStore(paths),
                    SystemIcons.Application);

                const int workAreaHeight = 728;
                Assert.True(form.MinimumSize.Height <= workAreaHeight,
                    $"Minimum height {form.MinimumSize.Height} exceeds a {workAreaHeight}px work area.");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        });
    }

    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(3, 4, true)]
    [InlineData(4, 4, true)]
    [InlineData(48, 24, true)]
    public void AccountCardPaintAcceptsTransientOrNormalClientBounds(int width, int height, bool active)
    {
        OnSta(() =>
        {
            using var card = new AccountCardPanel { Size = new Size(width, height), IsActive = active };
            Assert.Equal(new Size(width, height), card.ClientSize);
            using var image = new Bitmap(width, height);
            using Graphics graphics = Graphics.FromImage(image);
            using var args = new PaintEventArgs(graphics, card.ClientRectangle);
            MethodInfo paint = typeof(AccountCardPanel).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.NotNull(paint);
            paint.Invoke(card, [args]);
        });
    }

    private static void OnSta(Action action)
    {
        Exception? observed = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception error) { observed = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Windows form test did not finish.");
        if (observed is not null) ExceptionDispatchInfo.Capture(observed).Throw();
    }

    private sealed class NeverReadLimits : ICodexProtocolClient
    {
        public Task<AccountLimits> ReadLimitsAsync(string root, CancellationToken token) =>
            throw new InvalidOperationException("This layout test never reads account limits.");
    }

    private sealed class InactiveProcess(string root) : ICodexProcessManager
    {
        public bool IsRunning => false;
        public int? ActiveAccount => null;
        public int? PendingAccount => null;
        public int? LastAccount => null;
        public string ActiveCodexHome => root;
        public event EventHandler? ProcessExited { add { } remove { } }
        public Task StartAsync(int account, bool resumeLast, CancellationToken token) =>
            throw new InvalidOperationException("This layout test never launches Codex.");
    }
}

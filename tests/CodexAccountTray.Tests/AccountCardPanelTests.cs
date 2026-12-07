using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace CodexAccountTray.Tests;

public sealed class AccountCardPanelTests
{
    [Fact]
    public void Defaults_MatchVariantAStyle()
    {
        using var card = new AccountCardPanel();

        Assert.Equal(14, card.CornerRadius);
        Assert.False(card.IsActive);
        Assert.Equal(Color.FromArgb(39, 50, 61), card.BorderColor);
        Assert.Equal(Color.FromArgb(64, 132, 214), card.ActiveBorderColor);
    }

    [Theory]
    [InlineData(2, 2, false, 14)]
    [InlineData(3, 4, true, 14)]
    [InlineData(4, 4, true, 14)]
    [InlineData(48, 24, true, 14)]
    [InlineData(48, 24, true, int.MaxValue)]
    public void PaintDoesNotCreateAnEmptyOrOverflowingRoundedBorder(int width, int height, bool active, int radius)
    {
        using var card = new AccountCardPanel
        {
            Size = new Size(width, height),
            IsActive = active,
            CornerRadius = radius,
        };
        Assert.Equal(new Size(width, height), card.ClientSize);
        using var image = new Bitmap(width, height);
        using Graphics graphics = Graphics.FromImage(image);
        using var args = new PaintEventArgs(graphics, card.ClientRectangle);
        MethodInfo paint = typeof(AccountCardPanel).GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.NotNull(paint);
        paint.Invoke(card, [args]);
    }
}

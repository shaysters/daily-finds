namespace DailyFinds;

public class DonateTests
{
    [Fact]
    public void TheHelpMenuOpensTheDonatePage() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var help = desk.Form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "&Help");
        help.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "&Donate to shaysters").PerformClick();
        Assert.Equal("https://www.paypal.com/paypalme/shaysters", Assert.Single(desk.Opened).AbsoluteUri);
        Assert.Equal("Opened the donation page on PayPal in your browser.", desk.Form.Status.Text);
    });
}

using RetroMania.Core.Emulators;

namespace RetroMania.Tests;

public class NetplayTests
{
    [Fact]
    public void Hosting_and_joining_give_retroarch_its_options()
    {
        Assert.Equal(["--host", "--port", "55435"], new Netplay(true).Arguments());
        Assert.Equal(["--connect", "192.168.1.20", "--port", "55440", "--nick", "Player One"],
            new Netplay(false, " 192.168.1.20 ", 55440, "-Player \"One\";").Arguments());
    }

    [Theory]
    [InlineData("192.168.1.20", 55435, true)]
    [InlineData("my-pc.local", 55435, true)]
    [InlineData("fe80::1", 55435, true)]
    [InlineData("", 55435, false)]
    [InlineData("--appendconfig", 55435, false)]
    [InlineData("my pc", 55435, false)]
    [InlineData("192.168.1.20", 80, false)]
    public void An_address_must_look_like_one(string address, int port, bool fine) =>
        Assert.Equal(fine, Netplay.Problem(address, port) is null);

    [Fact]
    public void A_port_typed_after_the_address_is_split_off()
    {
        Assert.Equal(("192.168.1.20", 55440), Netplay.Split(" 192.168.1.20:55440 "));
        Assert.Equal(("my-pc", Netplay.DefaultPort), Netplay.Split("my-pc"));
        Assert.Equal(("fe80::1", Netplay.DefaultPort), Netplay.Split("fe80::1"));
    }
}

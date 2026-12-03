using System.Text;
using Xunit;

namespace BoardFeed.Tests;

public class DpfFileTests
{
    [Theory]
    [InlineData("SCHOOL-DAK01 (Replay)", "SCHOOL-DAK01+%28Replay%29")]
    [InlineData("GYM-PC (Replay-Ribbon)", "GYM-PC+%28Replay-Ribbon%29")]
    [InlineData("PC (Café #1)", "PC+%28Caf%C3%A9+%231%29")]
    [InlineData("a*b.c_d-e", "a*b.c_d-e")]                 // the characters that stay as they are
    [InlineData("x~y!z", "x%7Ey%21z")]                     // everything else is %XX, uppercase hex
    public void FormEncode_matches_the_DMP_player(string name, string encoded) =>
        Assert.Equal(encoded, DpfFile.FormEncode(name));

    [Fact]
    public void Content_is_one_ascii_line_with_crlf_and_no_bom()
    {
        var bytes = DpfFile.Bytes("SCHOOL-DAK01 (Replay)");
        Assert.Equal(Encoding.ASCII.GetBytes("src=ndi://*?name=SCHOOL-DAK01+%28Replay%29\r\n"), bytes);
        Assert.NotEqual(0xEF, bytes[0]);                    // no UTF-8 byte-order mark
        Assert.All(bytes, b => Assert.True(b < 0x80));
        Assert.Equal(1, Encoding.ASCII.GetString(bytes).Count(c => c == '\n'));
    }

    [Theory]
    [InlineData("GYM-PC (Replay-Ribbon)", "src=ndi://*?name=GYM-PC+%28Replay-Ribbon%29\r\n")]
    [InlineData("PC (Café #1)", "src=ndi://*?name=PC+%28Caf%C3%A9+%231%29\r\n")]
    public void Content_for_the_spec_examples(string name, string content) =>
        Assert.Equal(content, DpfFile.Content(name));

    [Theory]
    [InlineData("SCHOOL-DAK01 (Replay-Main)", "BF-Name SCHOOL-DAK01 (Replay-Main).dpf")]
    [InlineData("GYM-PC (Replay-Ribbon)", "BF-Name GYM-PC (Replay-Ribbon).dpf")]
    [InlineData("PC (Café #1)", "BF-Name PC (Café #1).dpf")]
    [InlineData("PC (a/b:c*d?e\"f<g>h|i\\j)", "BF-Name PC (a b c d e f g h i j).dpf")]
    public void FileName_is_BF_Name_and_the_source_name_with_unusable_characters_as_spaces(string name, string file) =>
        Assert.Equal(file, DpfFile.FileName(name));

    [Theory]
    [InlineData("GYM-PC (Replay-Main)", true)]
    [InlineData("GYM-PC2 (Replay-Main)", false)]     // another PC whose name starts the same
    [InlineData("OTHER-PC (Replay-Main)", false)]
    [InlineData("gym-pc (Replay-Main)", false)]      // NDI writes the computer name in capitals
    public void IsFromComputer_checks_the_capitalised_name_and_bracket(string source, bool local) =>
        Assert.Equal(local, DpfFile.IsFromComputer(source, ["gym-pc"]));

    [Fact]
    public void ThisComputerNames_are_capitalised()
    {
        var names = DpfFile.ThisComputerNames();
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.Equal(n.ToUpperInvariant(), n));
    }

    [Fact]   // the form a player connects to directly: src=ndi://192.168.1.50:5961
    public void Dpf_by_address()
    {
        Assert.Equal("src=ndi://192.168.1.50:5961\r\n", DpfFile.AddressContent("192.168.1.50:5961"));
        Assert.Equal(System.Text.Encoding.ASCII.GetBytes("src=ndi://192.168.1.50:5961\r\n"), DpfFile.AddressBytes(" 192.168.1.50:5961 "));
        Assert.Equal("BF-IP GYM-PC (Board2).dpf", DpfFile.AddressFileName("GYM-PC (Board2)"));
        Assert.Null(DpfFile.AddressProblem("gym-pc.local:5962"));
        Assert.NotNull(DpfFile.AddressProblem(null));
        Assert.NotNull(DpfFile.AddressProblem("192.168.1.50"));
        Assert.NotNull(DpfFile.AddressProblem("192.168.1.50:99999"));
        Assert.NotNull(DpfFile.AddressProblem("a b:5961"));
        Assert.Throws<ArgumentException>(() => DpfFile.AddressContent("192.168.1.50\r\nsrc=x:1"));
    }
}

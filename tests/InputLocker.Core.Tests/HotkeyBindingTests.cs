using InputLocker.Core.Hooks;
using InputLocker.Core.Settings;

public class HotkeyBindingTests
{
    [Fact]
    public void Parse_SingleFunctionKey()
    {
        var b = HotkeyBinding.Parse("F11");
        Assert.Equal(0x7A, b.Vk);
        Assert.False(b.Ctrl);
        Assert.False(b.ModifiersOnly);
        Assert.Equal("F11", b.ToString());
    }

    [Fact]
    public void Parse_ComboWithModifiers()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        Assert.Equal(0x55, b.Vk);
        Assert.True(b.Ctrl);
        Assert.True(b.Alt);
        Assert.True(b.Shift);
        Assert.False(b.Win);
    }

    [Fact]
    public void Parse_ModifiersOnly()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift");
        Assert.Equal(0, b.Vk);
        Assert.True(b.ModifiersOnly);
    }

    [Theory]
    [InlineData("")]
    [InlineData("F99")]
    [InlineData("Ctrl+")]
    [InlineData("Banana")]
    public void Parse_Invalid_Throws(string text)
    {
        Assert.Throws<FormatException>(() => HotkeyBinding.Parse(text));
    }

    [Fact]
    public void Matches_OrderIndependent()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0, 0x55 };
        Assert.True(b.Matches(0x55, keys));
        // Trigger on a modifier whose partners are all held
        Assert.True(b.Matches(0xA2, keys));
    }

    [Fact]
    public void Matches_RejectsMissingModifier()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0x55 }; // no Shift
        Assert.False(b.Matches(0x55, keys));
    }

    [Fact]
    public void Matches_RejectsExtraModifier()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift+U");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0, 0x5B, 0x55 }; // Win too
        Assert.False(b.Matches(0x55, keys));
    }

    [Fact]
    public void ParseOrDefault_Uses_Text_When_Valid()
    {
        var b = HotkeyBinding.ParseOrDefault("Ctrl+F10", "F11");
        Assert.Equal(HotkeyBinding.Parse("Ctrl+F10"), b);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Banana")]
    [InlineData("Ctrl+")]
    public void ParseOrDefault_Falls_Back_When_Text_Is_Corrupt(string? text)
    {
        var b = HotkeyBinding.ParseOrDefault(text, "F11");
        Assert.Equal(HotkeyBinding.Parse("F11"), b);
        Assert.NotEqual(default, b);
    }

    [Fact]
    public void ParseOrDefault_Corrupt_Text_Falls_Back_To_Given_Default()
    {
        var b = HotkeyBinding.ParseOrDefault("not-a-key", AppSettings.DefaultUnlockHotkey);
        Assert.Equal(HotkeyBinding.Parse(AppSettings.DefaultUnlockHotkey), b);
    }

    [Fact]
    public void Matches_ModifiersOnly_FiresWhenAllHeld()
    {
        var b = HotkeyBinding.Parse("Ctrl+Alt+Shift");
        var keys = new HashSet<int> { 0xA2, 0xA4, 0xA0 };
        Assert.True(b.Matches(0xA0, keys));
    }
}

using InputLocker.Core.Engine;

public class DeviceControlFilterTests
{
    [Theory]
    [InlineData("Synaptics TouchPad")]
    [InlineData("ELAN Precision Touchpad")]
    [InlineData("HID-compliant touch pad")]
    [InlineData("Goodix TouchPad")]
    [InlineData("ALPS TrackPad")]
    [InlineData("HID Digitizer")]
    [InlineData("Precision TouchPad")]
    [InlineData("sYnApTiCs ToUcHpAd")]
    public void Candidate_MatchesTouchpadNames(string friendlyName)
        => Assert.True(DeviceControl.IsTouchpadCandidate(friendlyName));

    [Theory]
    [InlineData("Touchscreen Display")]
    [InlineData("Pen Digitizer")]
    [InlineData("Stylus")]
    [InlineData("HID-compliant mouse")]
    [InlineData("USB Input Device")]
    [InlineData("Precision Touch Pad Touchscreen")]
    [InlineData("ELAN touchpad stylus")]
    [InlineData("")]
    public void Candidate_RejectsNonTouchpadsAndTouchscreens(string friendlyName)
        => Assert.False(DeviceControl.IsTouchpadCandidate(friendlyName));
}

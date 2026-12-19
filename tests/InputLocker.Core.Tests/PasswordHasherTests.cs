using InputLocker.Core.Settings;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_Then_Verify_True()
    {
        var (h, s) = PasswordHasher.Hash("s3cret");
        Assert.True(PasswordHasher.Verify("s3cret", h, s));
    }

    [Fact]
    public void Verify_Wrong_False()
    {
        var (h, s) = PasswordHasher.Hash("s3cret");
        Assert.False(PasswordHasher.Verify("wrong", h, s));
    }

    [Fact]
    public void Hash_Is_Salted()
    {
        var a = PasswordHasher.Hash("x");
        var b = PasswordHasher.Hash("x");
        Assert.NotEqual(a.Hash, b.Hash);
    }
}

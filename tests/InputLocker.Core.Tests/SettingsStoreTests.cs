using InputLocker.Core.Settings;

public class SettingsStoreTests
{
    [Fact]
    public void RoundTrip_Preserves_Values()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        var store = new SettingsStore(path);
        var s = new AppSettings { Alpha = 200, LockHotkey = "F10" };
        store.Save(s);
        var loaded = store.Load();
        Assert.Equal(200, loaded.Alpha);
        Assert.Equal("F10", loaded.LockHotkey);
    }

    [Fact]
    public void Corrupt_File_Falls_Back_To_Defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, "{ not json");
        Assert.Equal(AppSettings.DefaultAlpha, new SettingsStore(path).Load().Alpha);
    }

    [Fact]
    public void Explicit_Null_Password_Fields_Normalize_To_Empty()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, """{"PasswordHash":null,"PasswordSalt":null}""");

        var loaded = new SettingsStore(path).Load();

        Assert.Equal("", loaded.PasswordHash);
        Assert.Equal("", loaded.PasswordSalt);
        Assert.False(loaded.HasPassword);
    }

    [Fact]
    public void Saved_File_Contains_No_Plaintext_Password()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var store = new SettingsStore(path);
        var (h, s) = PasswordHasher.Hash("hunter2");
        store.Save(new AppSettings { PasswordHash = h, PasswordSalt = s });
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("hunter2", text);
    }
}

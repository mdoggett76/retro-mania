using Mania.Common.Ai;
using Mania.Common.Suite;
using RetroMania.Core.Ai;
using RetroMania.Core.Data;
using RetroMania.Core.Security;

namespace RetroMania.Tests;

public class AiSetupTests
{
    private static (LibraryDatabase Db, SharedFolder Shared) Start(TempDir tmp) =>
        (new LibraryDatabase(Path.Combine(tmp.Path, "library.db")), new SharedFolder(Path.Combine(tmp.Path, "Mania")));

    private static AiSetup Open(LibraryDatabase db, SharedFolder shared) => new(db, new AiSettings(shared, AiSetup.Program));

    [Fact]
    public void What_the_library_held_becomes_the_suites()
    {
        using var tmp = new TempDir();
        var (db, shared) = Start(tmp);
        db.SetSetting("lists.ai", "openai");
        db.SetSetting("lists.openai.key", SecretStore.Protect("not-a-real-key"));
        db.SetSetting("lists.openai.model", "gpt-x");
        db.SetSetting("lists.custom.url", "http://localhost:1234/v1");
        db.SetSetting("ai.assist.model.openai", "paints");

        var ai = Open(db, shared);

        Assert.Equal(("openai", "not-a-real-key", "gpt-x"), (ai.Engine, ai.Key("openai"), ai.Model("openai")));
        Assert.Equal(("http://localhost:1234/v1", "paints"), (ai.CustomUrl, ai.ImageModel("openai")));
        var others = new AiSettings(shared, "theme-mania");
        Assert.Equal(("openai", "not-a-real-key"), (others.Engine, others.Key("openai")));

        // The library's own copy stays for an older Retro Mania, until the key is changed.
        Assert.NotNull(db.GetSetting("lists.openai.key"));
        ai.SetKey("openai", null);
        Assert.Null(Open(db, shared).Key("openai"));
        Assert.Null(db.GetSetting("lists.openai.key"));
    }

    [Fact]
    public void Without_a_usable_shared_file_the_library_is_used_as_before()
    {
        using var tmp = new TempDir();
        var (db, shared) = Start(tmp);
        Directory.CreateDirectory(shared.Path);
        File.WriteAllText(shared.AiFile, "{ damaged");
        db.SetSetting("lists.ai", "claude");

        var ai = Open(db, shared);
        Assert.Equal("claude", ai.Engine);
        ai.Engine = "gemini";
        ai.SetKey("gemini", "k");
        ai.SetModel("gemini", "m");
        ai.CustomUrl = "http://localhost:1/v1";

        ai = Open(db, shared);
        Assert.Equal(("gemini", "k", "m", "http://localhost:1/v1"), (ai.Engine, ai.Key("gemini"), ai.Model("gemini"), ai.CustomUrl));
        Assert.Equal("{ damaged", File.ReadAllText(shared.AiFile));
    }

    [Fact]
    public void A_new_library_takes_what_the_suite_already_has()
    {
        using var tmp = new TempDir();
        var (db, shared) = Start(tmp);
        var theme = new AiSettings(shared, "theme-mania");
        Assert.True(theme.Import("claude", new Dictionary<string, AiServiceSetup> { ["claude"] = new(Key: "k") }));

        var ai = Open(db, shared);
        Assert.Equal(("claude", "k"), (ai.Engine, ai.Key("claude")));
        Assert.Null(db.GetSetting("lists.ai"));
    }
}

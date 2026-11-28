using ScreenMate.Core.Secrets;

namespace ScreenMate.Core.Tests;

public class SecretStoreTests
{
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"screenmate-secrets-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Set_ThenGet_ReturnsSameValue()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "sk-secret-value");

        Assert.True(store.TryGet("token-usage", "minimaxKey", out var value));
        Assert.Equal("sk-secret-value", value);
    }

    [Fact]
    public void StoredFile_ContainsNoPlaintext()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "sk-super-secret");

        var path = Path.Combine(root, "token-usage.json");
        Assert.True(File.Exists(path));

        var content = File.ReadAllText(path);
        Assert.DoesNotContain("sk-super-secret", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_AreIsolatedPerPlugin()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "value-a");
        store.Set("other-plugin", "minimaxKey", "value-b");

        Assert.True(store.TryGet("token-usage", "minimaxKey", out var a));
        Assert.True(store.TryGet("other-plugin", "minimaxKey", out var b));
        Assert.Equal("value-a", a);
        Assert.Equal("value-b", b);
    }

    [Fact]
    public void Metadata_ReportsConfiguredWithoutExposingValue()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "sk-secret-value");

        var metadata = store.GetMetadata("token-usage", new[] { "minimaxKey", "mimoKey" });

        Assert.Equal(2, metadata.Count);
        var minimax = metadata[0];
        Assert.Equal("minimaxKey", minimax.Key);
        Assert.True(minimax.Configured);
        Assert.NotNull(minimax.UpdatedAt);

        var mimo = metadata[1];
        Assert.Equal("mimoKey", mimo.Key);
        Assert.False(mimo.Configured);
        Assert.Null(mimo.UpdatedAt);
    }

    [Fact]
    public void Delete_RemovesValue()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "value");
        Assert.True(store.Delete("token-usage", "minimaxKey"));

        Assert.False(store.TryGet("token-usage", "minimaxKey", out _));
        Assert.False(File.Exists(Path.Combine(root, "token-usage.json")));
    }

    [Fact]
    public void Set_WithEmptyValue_ClearsSecret()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "value");
        store.Set("token-usage", "minimaxKey", string.Empty);

        Assert.False(store.TryGet("token-usage", "minimaxKey", out _));
    }

    [Fact]
    public void DeletePlugin_RemovesAllSecrets()
    {
        var root = CreateTempDir();
        var store = new SecretStore(root);

        store.Set("token-usage", "minimaxKey", "value-a");
        store.Set("token-usage", "mimoKey", "value-b");

        store.DeletePlugin("token-usage");

        Assert.False(store.TryGet("token-usage", "minimaxKey", out _));
        Assert.False(File.Exists(Path.Combine(root, "token-usage.json")));
    }

    [Fact]
    public void CorruptedFile_IsTreatedAsNoSecrets()
    {
        var root = CreateTempDir();
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "token-usage.json"), "{ this is not json");

        var store = new SecretStore(root);

        Assert.False(store.TryGet("token-usage", "minimaxKey", out _));
        var metadata = store.GetMetadata("token-usage", new[] { "minimaxKey" });
        Assert.False(metadata[0].Configured);
    }
}

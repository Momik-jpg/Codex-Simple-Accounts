using System.Text;
using System.Text.Json;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class AccountProfileReaderTests
{
    [Fact]
    public void ReadName_UsesProfileNameFromIdToken()
    {
        byte[] auth = CreateAuth("account-1", "Daniela Maag");

        Assert.Equal("Daniela Maag", AccountProfileReader.ReadName(auth));
    }

    [Fact]
    public void ReadName_ReturnsNullForInvalidAuth()
    {
        Assert.Null(AccountProfileReader.ReadName("not-json"u8.ToArray()));
    }

    [Fact]
    public void ReadAccountId_ReadsStoredIdentity()
    {
        byte[] auth = CreateAuth("account-42", "Test");

        Assert.Equal("account-42", AccountProfileReader.ReadAccountId(auth));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"tokens":null}""")]
    [InlineData("""{"tokens":[]}""")]
    [InlineData("""{"tokens":{"id_token":42,"account_id":77}}""")]
    public void MetadataWithUnexpectedTypesDoesNotPreventReadingOtherAccounts(string json)
    {
        byte[] auth = Encoding.UTF8.GetBytes(json);

        Assert.Null(AccountProfileReader.ReadName(auth));
        Assert.Null(AccountProfileReader.ReadAccountId(auth));
    }

    [Theory]
    [InlineData("null", null)]
    [InlineData("""{"name":42}""", null)]
    [InlineData("""{"https://api.openai.com/profile":false,"name":" Profilprobe "}""", "Profilprobe")]
    public void DisplayNameUsesOnlyTextMetadata(string payload, string? expected)
    {
        byte[] auth = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tokens = new { id_token = $".{Base64Url(payload)}." }
        });

        Assert.Equal(expected, AccountProfileReader.ReadName(auth));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void BlankAccountIdIsNotTreatedAsAUsableIdentifier(string id)
    {
        Assert.Null(AccountProfileReader.ReadAccountId(CreateAuth(id, "Fiktives Profil")));
    }

    private static byte[] CreateAuth(string accountId, string name)
    {
        string header = Base64Url("""{"alg":"none"}""");
        string payload = Base64Url(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["https://api.openai.com/profile"] = new Dictionary<string, string> { ["name"] = name },
            ["sub"] = "user"
        }));
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            tokens = new { account_id = accountId, id_token = $"{header}.{payload}." }
        });
    }

    private static string Base64Url(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

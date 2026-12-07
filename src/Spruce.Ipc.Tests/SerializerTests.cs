namespace Spruce.Ipc.Tests;

public class SerializerTests
{
    [Theory]
    [InlineData("not json")]
    [InlineData("{\"op\":\"hello\",")]
    [InlineData("[1,2,3]")]
    [InlineData("\"hello\"")]
    [InlineData("{\"id\":1}")]                       // no op
    [InlineData("{\"op\":5,\"id\":1}")]              // op not a string
    public void Malformed_json_is_reported(string json)
    {
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(IpcErrorCode.MalformedJson, e.Code);
    }

    [Theory]
    [InlineData("""{"op":"scanJunk","id":4}""")]                                   // required list missing
    [InlineData("""{"op":"scanJunk","id":4,"ruleIds":null}""")]                    // null for non-nullable
    [InlineData("""{"op":"scanJunk","id":4,"ruleIds":"junk.a"}""")]                // wrong type
    [InlineData("""{"op":"defenderScan","id":4,"kind":0}""")]                      // enum as number
    [InlineData("""{"op":"defenderScan","id":4,"kind":"deep"}""")]                 // enum value unknown
    [InlineData("""{"op":"runMaintenance","id":4,"actionId":{"$ref":"x"}}""")]
    public void Wrong_body_for_a_known_op_is_malformed_and_keeps_the_id(string json)
    {
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(IpcErrorCode.MalformedJson, e.Code);
        Assert.Equal(4, e.RequestId);
    }

    [Theory]
    [InlineData("""{"op":"runScript","id":12,"script":"rm -rf"}""")]
    [InlineData("""{"op":"Hello","id":12}""")]     // ops are case-sensitive
    [InlineData("""{"op":"","id":12}""")]
    public void Unknown_op_is_reported_with_its_id(string json)
    {
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(IpcErrorCode.UnknownOp, e.Code);
        Assert.Equal(12, e.RequestId);
    }

    [Fact]
    public void Deep_nesting_is_rejected()
    {
        var json = "{\"op\":\"listRuns\",\"id\":1,\"x\":" + new string('[', 200) + new string(']', 200) + "}";
        var e = Assert.Throws<IpcProtocolException>(() => IpcSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(IpcErrorCode.MalformedJson, e.Code);
    }

    [Fact]
    public void Optional_fields_default_when_absent()
    {
        var m = IpcSerializer.Deserialize("""{"op":"applyTweaks","id":2,"changes":[{"id":"a.b","on":true}],"expertMode":false}"""u8);
        var r = Assert.IsType<ApplyTweaksRequest>(m);
        Assert.False(r.ContinueWithoutRestorePoint);
        Assert.True(Assert.Single(r.Changes).On);
    }

    [Fact]
    public void Unknown_extra_properties_are_ignored()
    {
        var m = IpcSerializer.Deserialize("""{"op":"listRuns","id":2,"extra":"x"}"""u8);
        Assert.IsType<ListRunsRequest>(m);
    }
}

public class ValidatorTests
{
    [Theory]
    [InlineData("privacy.telemetry", true)]
    [InlineData("junk.windows-temp", true)]
    [InlineData("maint.flush-dns", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData("a..b", false)]
    [InlineData(@"C:\Windows\System32", false)]
    [InlineData("../../etc", false)]
    [InlineData("%TEMP%", false)]
    [InlineData("junk.*", false)]
    [InlineData("a b", false)]
    [InlineData(".hidden", false)]
    [InlineData("cmd.exe /c calc", false)]
    public void Ids_are_plain_tokens(string id, bool ok) => Assert.Equal(ok, RequestValidator.IsValidId(id));

    [Fact]
    public void Id_length_is_capped() => Assert.False(RequestValidator.IsValidId(new string('a', 129)));

    [Fact]
    public void Requests_are_checked()
    {
        Assert.Null(RequestValidator.Validate(new ScanJunkRequest(["junk.a"]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new ScanJunkRequest(["junk.a"]) { Id = 0 }));
        Assert.NotNull(RequestValidator.Validate(new ScanJunkRequest([]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new ScanJunkRequest([@"C:\x"]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new ApplyTweaksRequest([new("a", true), new("a", false)], false) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new CleanJunkRequest("short", ["i1"]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new RemoveAppxRequest(["Microsoft.Bing News"]) { Id = 1 }));
        Assert.NotNull(RequestValidator.Validate(new DetectTweaksRequest(Enumerable.Range(0, 2001).Select(i => "t" + i).ToList()) { Id = 1 }));
        Assert.Null(RequestValidator.Validate(new DetectTweaksRequest([]) { Id = 1 }));
    }
}

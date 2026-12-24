using System.Text;
using System.Text.Json;
using NOVA.Contracts.Automation;
using Xunit;

namespace NOVA.PowerShell.Tests;

public sealed class PowerShellProtocolTests
{
    private const string ScriptSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ManifestSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void ParseReadyMessage_accepts_valid_ready_and_init_failure_messages()
    {
        var ready = PowerShellProtocol.ParseReadyMessage(
            $$"""
            {"protocolVersion":1,"status":"Ready","moduleId":"nova.host.probe","moduleVersion":"1.0.0","moduleScriptSha256":"{{ScriptSha}}","moduleManifestSha256":"{{ManifestSha}}","psVersion":"7.6.11","psEdition":"Core"}
            """);
        Assert.Equal("nova.host.probe", ready.ModuleId);
        Assert.Equal("1.0.0", ready.ModuleVersion);
        Assert.Equal("7.6.11", ready.PsVersion);
        Assert.Equal("Core", ready.PsEdition);

        var failure = Assert.Throws<PowerShellProtocolException>(() =>
            PowerShellProtocol.ParseReadyMessage(
                """{"protocolVersion":1,"status":"InitFailed","errorCode":"module_hash_mismatch","safeMessage":"Init failed."}"""));
        Assert.Equal("module_hash_mismatch", failure.ErrorCode);
    }

    [Theory]
    [InlineData("""{"protocolVersion":1,"status":"Ready","moduleId":"nova.host.probe","moduleVersion":"1.0.0","moduleScriptSha256":"aaaa","moduleManifestSha256":"bbbb","psVersion":"7.6.11","psEdition":"Core"}""")]
    [InlineData("""{"protocolVersion":2,"status":"Ready","moduleId":"nova.host.probe","moduleVersion":"1.0.0","moduleScriptSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","moduleManifestSha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","psVersion":"7.6.11","psEdition":"Core"}""")]
    [InlineData("""{"protocolVersion":1,"status":"Ready","moduleId":"nova.host.probe","moduleVersion":"1.0.0","moduleScriptSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","moduleManifestSha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","psVersion":"7.6.11","psEdition":"Core","extra":true}""")]
    [InlineData("""{"protocolVersion":1,"status":"Ready","moduleId":"nova.host.probe","moduleVersion":"bad","moduleScriptSha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","moduleManifestSha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","psVersion":"7.6.11","psEdition":"Core"}""")]
    [InlineData("""{"protocolVersion":1,"status":"Unknown"}""")]
    [InlineData("""not-json""")]
    public void ParseReadyMessage_rejects_invalid_handshakes(string line)
    {
        Assert.Throws<PowerShellProtocolException>(() => PowerShellProtocol.ParseReadyMessage(line));
    }

    [Fact]
    public void ParseReadyMessage_rejects_duplicate_fields_and_wrong_protocol_version()
    {
        var duplicate = Assert.Throws<PowerShellProtocolException>(() =>
            PowerShellProtocol.ParseReadyMessage(
                """{"protocolVersion":1,"status":"Ready","status":"Ready"}"""));
        Assert.Equal("worker_handshake_invalid", duplicate.ErrorCode);

        var version = Assert.Throws<PowerShellProtocolException>(() =>
            PowerShellProtocol.ParseReadyMessage(
                """{"protocolVersion":9,"status":"InitFailed","errorCode":"module_hash_mismatch","safeMessage":"Init failed."}"""));
        Assert.Equal("protocol_version_mismatch", version.ErrorCode);
    }

    [Fact]
    public void ParseResponseMessage_accepts_valid_success_and_failure_messages()
    {
        var success = PowerShellProtocol.ParseResponseMessage(
            CreateResponseJson("Succeeded", """{"schemaVersion":1}""", "[]", "null", "null"));
        Assert.Equal("Succeeded", success.Status);
        Assert.Equal("corr-1", success.CorrelationId);
        Assert.NotNull(success.Data);
        Assert.Null(success.ErrorCode);
        Assert.Empty(success.Warnings);

        var failure = PowerShellProtocol.ParseResponseMessage(
            CreateResponseJson("Failed", "null", """["function_warning_redacted"]""", "\"function_failed\"", "\"Failed.\"" ));
        Assert.Equal("Failed", failure.Status);
        Assert.Null(failure.Data);
        Assert.Equal("function_failed", failure.ErrorCode);
        Assert.Equal(["function_warning_redacted"], failure.Warnings);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1}""")]
    [InlineData("""{"schemaVersion":2,"correlationId":"corr-1","status":"Failed","data":null,"warnings":[],"errorCode":"function_failed","safeMessage":"Failed.","startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Succeeded","data":{"schemaVersion":1},"warnings":[],"errorCode":null,"safeMessage":null,"startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho","rawCommand":"whoami"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Succeeded","data":{"schemaVersion":1},"warnings":[],"errorCode":null,"safeMessage":null,"startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"bad correlation","status":"Succeeded","data":{"schemaVersion":1},"warnings":[],"errorCode":null,"safeMessage":null,"startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Succeeded","data":null,"warnings":[],"errorCode":null,"safeMessage":null,"startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Succeeded","data":{"schemaVersion":1},"warnings":[],"errorCode":"unexpected","safeMessage":null,"startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Failed","data":{"leak":true},"warnings":[],"errorCode":"function_failed","safeMessage":"Failed.","startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Failed","data":null,"warnings":["secret value with spaces"],"errorCode":"function_failed","safeMessage":"Failed.","startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Failed","data":null,"warnings":[],"errorCode":"function_failed","safeMessage":"Failed.","startedUtc":"2026-12-23T00:00:00Z","durationMs":-1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}""")]
    [InlineData("""{"schemaVersion":1,"correlationId":"corr-1","status":"Failed","data":null,"warnings":[],"errorCode":"function_failed","safeMessage":"Failed.","startedUtc":"2026-12-23T00:00:00Z","durationMs":1,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho","functionId":"Get-NovaHostProbeEcho"}""")]
    public void ParseResponseMessage_rejects_malformed_or_unsafe_messages(string line)
    {
        Assert.Throws<PowerShellProtocolException>(() => PowerShellProtocol.ParseResponseMessage(line));
    }

    [Fact]
    public void ParseResponseMessage_rejects_warning_overflow()
    {
        var warnings = "[" + string.Join(",", Enumerable.Repeat("\"function_warning_redacted\"", 17)) + "]";
        var line = CreateResponseJson("Failed", "null", warnings, "\"function_failed\"", "\"Failed.\"");
        Assert.Throws<PowerShellProtocolException>(() => PowerShellProtocol.ParseResponseMessage(line));
    }

    [Fact]
    public async Task ProtocolLineReader_enforces_line_size_limit_and_handles_crlf()
    {
        await using var normal = new MemoryStream(Encoding.UTF8.GetBytes("first\r\nsecond\n"));
        var reader = new ProtocolLineReader(normal);
        Assert.Equal("first", Encoding.UTF8.GetString((await reader.ReadLineAsync(CancellationToken.None))!));
        Assert.Equal("second", Encoding.UTF8.GetString((await reader.ReadLineAsync(CancellationToken.None))!));
        Assert.Null(await reader.ReadLineAsync(CancellationToken.None));

        await using var oversized = new MemoryStream(Encoding.UTF8.GetBytes(new string('a', PowerShellHostContract.MaxProtocolLineBytes + 1)));
        var oversizedReader = new ProtocolLineReader(oversized);
        var exception = await Assert.ThrowsAsync<PowerShellProtocolException>(() =>
            oversizedReader.ReadLineAsync(CancellationToken.None));
        Assert.Equal("response_too_large", exception.ErrorCode);

        await using var truncated = new MemoryStream(Encoding.UTF8.GetBytes("incomplete"));
        var truncatedReader = new ProtocolLineReader(truncated);
        await Assert.ThrowsAsync<EndOfStreamException>(() => truncatedReader.ReadLineAsync(CancellationToken.None));
    }

    [Fact]
    public void SerializeRequest_produces_exact_typed_fields_and_rejects_oversized_requests()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nova-ps-protocol-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var module = TemporaryTestModule.Create(
                tempRoot,
                "nova.test.protocol",
                """
                Set-StrictMode -Version Latest
                function Get-NovaTestEcho {
                    [CmdletBinding()]
                    [OutputType([pscustomobject])]
                    param(
                        [Parameter(Mandatory)][string]$Text,
                        [Parameter()][long]$Count = 0,
                        [Parameter()][bool]$Flag = $false
                    )
                    [pscustomobject]@{ schemaVersion = 1; text = $Text; count = $Count; flag = $Flag }
                }
                Export-ModuleMember -Function @('Get-NovaTestEcho')
                """,
                [
                    new ApprovedPowerShellFunction(
                        "Get-NovaTestEcho",
                        [
                            new ApprovedPowerShellParameter("Text", PowerShellValueKind.String, Required: true, MinimumStringLength: 1, MaximumStringLength: 4096),
                            new ApprovedPowerShellParameter("Count", PowerShellValueKind.Integer),
                            new ApprovedPowerShellParameter("Flag", PowerShellValueKind.Boolean)
                        ],
                        [
                            new ApprovedPowerShellOutputField("schemaVersion", PowerShellValueKind.Integer)
                        ])
                ]);

            var registered = PowerShellModuleCatalog.Build([module.Descriptor]);
            var validated = new ValidatedPowerShellRequest(
                registered[module.Descriptor.ModuleId],
                module.Descriptor.Functions[0],
                "corr-1",
                1234,
                new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal)
                {
                    ["Text"] = PowerShellParameterValue.FromString("value"),
                    ["Count"] = PowerShellParameterValue.FromInteger(2),
                    ["Flag"] = PowerShellParameterValue.FromBoolean(true)
                });

            var line = PowerShellProtocol.SerializeRequest(validated, 1234);
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("corr-1", root.GetProperty("correlationId").GetString());
            Assert.Equal("value", root.GetProperty("parameters").GetProperty("Text").GetString());
            Assert.Equal(2, root.GetProperty("parameters").GetProperty("Count").GetInt64());
            Assert.True(root.GetProperty("parameters").GetProperty("Flag").GetBoolean());
            Assert.Equal(1234, root.GetProperty("timeoutMs").GetInt32());
            Assert.Equal(6, root.EnumerateObject().Count());

            var oversized = validated with
            {
                Parameters = new Dictionary<string, PowerShellParameterValue>(StringComparer.Ordinal)
                {
                    ["Text"] = PowerShellParameterValue.FromString(new string('x', PowerShellHostContract.MaxProtocolLineBytes))
                }
            };
            var exception = Assert.Throws<PowerShellProtocolException>(() =>
                PowerShellProtocol.SerializeRequest(oversized, 1234));
            Assert.Equal("request_too_large", exception.ErrorCode);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void Safe_message_mapping_never_echoes_arbitrary_input()
    {
        var message = PowerShellProtocol.GetHostSafeMessage("unknown_error_<script>alert(1)</script>");
        Assert.DoesNotContain("script", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert", message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            PowerShellProtocol.GetHostSafeMessage("queue_full"),
            PowerShellProtocol.GetHostSafeMessage("queue_full"));
        Assert.False(PowerShellProtocol.IsSafeIdentifier("bad id; Remove-Item"));
        Assert.False(PowerShellProtocol.IsSafeCorrelationId("bad correlation"));
        Assert.False(PowerShellProtocol.IsSafeVersion("7.6"));
        Assert.False(PowerShellProtocol.IsSha256("abc"));
    }

    internal static string CreateResponseJson(
        string status,
        string dataJson,
        string warningsJson,
        string errorCodeJson,
        string safeMessageJson) =>
        $$"""
        {"schemaVersion":1,"correlationId":"corr-1","status":"{{status}}","data":{{dataJson}},"warnings":{{warningsJson}},"errorCode":{{errorCodeJson}},"safeMessage":{{safeMessageJson}},"startedUtc":"2026-12-23T00:00:00.0000000+00:00","durationMs":1.5,"moduleId":"nova.host.probe","moduleVersion":"1.0.0","functionId":"Get-NovaHostProbeEcho"}
        """;
}

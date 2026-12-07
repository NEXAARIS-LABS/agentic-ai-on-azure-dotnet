using System.Collections.Concurrent;
using System.Text.Json;
using AgenticAi.Application;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Tools;
using AgenticAi.Identity;
using AgenticAi.Infrastructure.Audit;
using AgenticAi.Infrastructure.Memory;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AgenticAi.UnitTests;

/// <summary>The role check on each data tool, the audit trail, the daily count and the sign-in settings.</summary>
public class AccessControlTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_data_tool_refuses_a_documents_only_user_without_calling_the_data()
    {
        var audit = new RecordingAuditLog();
        var calls = 0;
        var tool = new RecordedTool(Tickets(() => calls++), new ChatReply(isDataAvailable: true), Context(TestUsers.DocumentsOnly, audit));

        var result = await tool.InvokeAsync(new AIFunctionArguments { ["customer_name"] = "Anna Cole" }, Cancellation);

        Assert.Equal("This tool isn't available to you.", result);
        Assert.Equal(0, calls);
        var entry = Assert.Single(audit.Entries);
        Assert.Equal((TestUsers.DocumentsOnly.Id, "list_tickets", (int?)null, ToolOutcome.Refused), (entry.UserId, entry.Tool, entry.Count, entry.Outcome));
    }

    [Fact]
    public async Task A_data_tool_records_the_row_count_for_a_user_who_may_use_it()
    {
        var audit = new RecordingAuditLog();
        var tool = new RecordedTool(Tickets(() => { }), new ChatReply(isDataAvailable: true), Context(TestUsers.DocumentsAndData, audit));

        await tool.InvokeAsync(new AIFunctionArguments { ["customer_name"] = "Anna Cole" }, Cancellation);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal((TestUsers.DocumentsAndData.Id, 2, ToolOutcome.Succeeded), (entry.UserId, entry.Count, entry.Outcome));
        Assert.Equal(Now, entry.At);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_data_tool_records_a_call_that_failed(bool rejected)
    {
        var audit = new RecordingAuditLog();
        Exception failure = rejected ? new DataToolException("The status isn't valid.") : new HttpRequestException("The server is down.");
        var tool = new RecordedTool(Tickets(() => throw failure), new ChatReply(isDataAvailable: true), Context(TestUsers.DocumentsAndData, audit));

        await tool.InvokeAsync(new AIFunctionArguments { ["customer_name"] = "Anna Cole" }, Cancellation);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal(((int?)null, ToolOutcome.Failed), (entry.Count, entry.Outcome));
    }

    [Fact]
    public async Task The_document_search_records_the_passages_it_returned()
    {
        var audit = new RecordingAuditLog();
        var tool = DocumentSearchTool.Create(
            ToolDescriptionProvider.Load(), new TwoPassages(), new ModelOptions { Name = "test-model" },
            new ChatReply(isDataAvailable: true), Context(TestUsers.DocumentsOnly, audit));

        await tool.InvokeAsync(new AIFunctionArguments { ["query"] = "annual leave" }, Cancellation);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal((TestUsers.DocumentsOnly.Id, "search_documents", (int?)2, ToolOutcome.Succeeded), (entry.UserId, entry.Tool, entry.Count, entry.Outcome));
    }

    [Fact]
    public void The_audit_log_writes_only_who_which_tool_when_how_many_and_the_outcome()
    {
        var logs = new CapturingLoggerProvider();
        using var services = new ServiceCollection().AddLogging(logging => logging.AddProvider(logs)).AddAuditLog().BuildServiceProvider();

        services.GetRequiredService<IAuditLog>().Record(new ToolAudit("user-1", "list_tickets", Now, 2, ToolOutcome.Succeeded));

        var record = Assert.Single(logs.Records);
        Assert.Equal(("AgenticAi.Audit", 5001, LogLevel.Information), (record.Category, record.EventId, record.Level));
        Assert.Equal(
            ["At", "Count", "Outcome", "Tool", "UserId", "{OriginalFormat}"],
            record.State.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal("user-1", record.State.Single(pair => pair.Key == "UserId").Value);
        Assert.Equal(2, record.State.Single(pair => pair.Key == "Count").Value);
    }

    [Fact]
    public async Task Counts_each_users_tokens_for_the_day_and_starts_again_the_next_day()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 6, 23, 59, 0, TimeSpan.Zero));
        var ledger = new InMemoryUsageLedger(clock);

        await ledger.AddTokensAsync("user-1", 300, Cancellation);
        await ledger.AddTokensAsync("user-1", 200, Cancellation);
        await ledger.AddTokensAsync("user-2", 50, Cancellation);
        Assert.Equal(500, await ledger.TokensUsedTodayAsync("user-1", Cancellation));
        Assert.Equal(50, await ledger.TokensUsedTodayAsync("user-2", Cancellation));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(0, await ledger.TokensUsedTodayAsync("user-1", Cancellation));
    }

    [Fact]
    public async Task A_development_token_carries_the_users_id_name_role_and_the_apis_scope()
    {
        var token = DevelopmentTokens.ForUser("secret", "api", DevelopmentUser.DocumentsOnly, new ManualClock(DateTimeOffset.UtcNow));

        var checkedToken = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = DevelopmentTokens.Issuer,
            ValidAudience = "api",
            IssuerSigningKey = DevelopmentTokens.Key("secret"),
        });

        Assert.True(checkedToken.IsValid, checkedToken.Exception?.Message);
        var claims = checkedToken.ClaimsIdentity;
        Assert.Equal("development-documents-only", claims.FindFirst(Roles.ObjectIdClaim)?.Value);
        Assert.Equal("Development user: documents only", claims.FindFirst(Roles.NameClaim)?.Value);
        Assert.Equal(Roles.DocumentsOnly, claims.FindFirst(Roles.RoleClaim)?.Value);
        Assert.Equal(Roles.ChatScope, claims.FindFirst(Roles.ScopeClaim)?.Value);
    }

    [Fact]
    public void A_services_token_has_its_role_and_no_scope()
    {
        var token = new JsonWebToken(DevelopmentTokens.ForService("secret", "mcp", "api", Roles.ToolsCall, TimeProvider.System));

        Assert.Equal("mcp", Assert.Single(token.Audiences));
        Assert.Equal(Roles.ToolsCall, token.GetClaim(Roles.RoleClaim).Value);
        Assert.False(token.TryGetClaim(Roles.ScopeClaim, out _));
    }

    [Theory]
    [InlineData(AuthMode.Development, "Production", "key", "api", null, "Development environment")]
    [InlineData(AuthMode.Development, "Development", null, "api", null, "Auth:SigningKey")]
    [InlineData(AuthMode.Development, "Development", "key", null, null, "Auth:ClientId")]
    [InlineData(AuthMode.Entra, "Production", null, "api", null, "Auth:TenantId")]
    [InlineData(AuthMode.Entra, "Production", null, null, "tenant", "Auth:ClientId")]
    public void Stops_at_start_up_when_the_sign_in_settings_are_incomplete(
        AuthMode mode, string environment, string? signingKey, string? clientId, string? tenantId, string named)
    {
        var options = new AuthOptions { Mode = mode, SigningKey = signingKey, ClientId = clientId, TenantId = tenantId };

        var error = Assert.Throws<InvalidOperationException>(() => AuthSettings.Check(options, new Environment(environment)));

        Assert.Contains(named, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AuthMode.Development, "Development")]
    [InlineData(AuthMode.Entra, "Production")]
    public void Accepts_complete_sign_in_settings(AuthMode mode, string environment)
    {
        var options = new AuthOptions { Mode = mode, SigningKey = "key", ClientId = "api", TenantId = "tenant" };

        AuthSettings.Check(options, new Environment(environment));
    }

    [Fact]
    public void Reads_no_key_vault_unless_its_address_is_set()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        var sources = builder.Configuration.Sources.Count;

        Assert.False(builder.AddKeyVaultSecretsIfConfigured());
        Assert.Equal(sources, builder.Configuration.Sources.Count);
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 6, 9, 0, 0, TimeSpan.Zero);

    private static ToolContext Context(ChatUser user, IAuditLog audit) => new(user, audit, new ManualClock(Now));

    private static AIFunction Tickets(Action onCall) => AIFunctionFactory.Create(
        (string? customer_name = null) =>
        {
            onCall();
            return new DataToolResult(
                [Row("ticketId", 541), Row("ticketId", 538)], RowCount: 2, HasMore: false);
        },
        new AIFunctionFactoryOptions { Name = "list_tickets", MarshalResult = (result, _, _) => new(result) });

    private static Dictionary<string, JsonElement> Row(string name, object value) =>
        new() { [name] = JsonSerializer.SerializeToElement(value) };

    private sealed class TwoPassages : IKnowledgeSearch
    {
        public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FoundChunk>>(
            [
                new("1", "handbook.md", "Leave", null, "You get 25 days of annual leave a year."),
                new("2", "handbook.md", "Leave", null, "Bank holidays are on top of annual leave."),
            ]);
    }

    private sealed class RecordingAuditLog : IAuditLog
    {
        private readonly ConcurrentQueue<ToolAudit> _entries = new();

        public IReadOnlyList<ToolAudit> Entries => [.. _entries];

        public void Record(ToolAudit entry) => _entries.Enqueue(entry);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed record LogRecord(string Category, int EventId, LogLevel Level, IReadOnlyList<KeyValuePair<string, object?>> State);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogRecord> Records { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Records);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<LogRecord> records) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (category == LoggingAuditLog.Category)
                {
                    records.Enqueue(new(category, eventId.Id, logLevel, state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
                }
            }
        }
    }
}

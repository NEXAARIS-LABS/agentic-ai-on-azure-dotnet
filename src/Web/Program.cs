using AgenticAi.Identity;
using AgenticAi.ServiceDefaults;
using AgenticAi.Web;
using AgenticAi.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.AddKeyVaultSecretsIfConfigured();
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var auth = builder.AddSignIn();
builder.AddBranding();
builder.Services.AddScoped<AccountRole>();
builder.Services.Configure<HeaderOptions>(builder.Configuration.GetSection(HeaderOptions.Section));

// A form post that isn't valid, such as one without its antiforgery token, gets 400 rather than an error page.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddHttpClient<ChatApi>(client =>
{
    client.BaseAddress = ChatApi.BaseAddress(builder.Configuration["ChatApi:BaseAddress"]);

    // The API decides how long to wait for the model.
    client.Timeout = Timeout.InfiniteTimeSpan;
});

var app = builder.Build();

app.UseSecurityHeaders(auth);
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapSignIn(auth);
app.MapDefaultEndpoints();

app.Run();

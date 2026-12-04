using AgenticAi.ServiceDefaults;
using AgenticAi.Web;
using AgenticAi.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient<ChatApi>(client =>
{
    client.BaseAddress = new Uri("https+http://api");

    // The API decides how long to wait for the model.
    client.Timeout = Timeout.InfiniteTimeSpan;
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapDefaultEndpoints();

app.Run();

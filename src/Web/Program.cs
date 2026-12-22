using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using UI;
using UI.Platform;
using Web.Platform;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Routes>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// wwwroot/appsettings.json (served from the API_URL env var by nginx in Docker).
var apiUrl = builder.Configuration["ApiUrl"];
if (string.IsNullOrWhiteSpace(apiUrl))
{
    apiUrl = "http://localhost:5000";
}

// Browser implementations of the UI platform services. Stores are singletons: the HTTP handlers use them.
builder.Services.AddSingleton(new WebHostOptions(builder.Configuration["TerminalKey"]));
builder.Services.AddSingleton<WebJs>();
builder.Services.AddSingleton<BrowserStorage>();
builder.Services.AddSingleton<ITokenStore, BrowserTokenStore>();
builder.Services.AddSingleton<ITerminalStore, BrowserTerminalStore>();
builder.Services.AddSingleton<IPreferences, BrowserPreferences>();
// Served by the API on this same PC: navigator.onLine doesn't matter, only whether the API answers.
if (LocalServerNetworkStatus.IsLoopback(apiUrl))
{
    builder.Services.AddSingleton<INetworkStatus, LocalServerNetworkStatus>();
}
else
{
    builder.Services.AddSingleton<INetworkStatus, BrowserNetworkStatus>();
}

builder.Services.AddSingleton<IHotkeyService, BrowserHotkeyService>();
builder.Services.AddSingleton<IReceiptPrinter, BrowserReceiptPrinter>();
builder.Services.AddSingleton<IDocumentPrinter, BrowserDocumentPrinter>();
builder.Services.AddSingleton<IFileSaver, BrowserFileSaver>();
builder.Services.AddSingleton<IHardwareStatus, BrowserHardwareStatus>();
builder.Services.AddSingleton<IAppInfo, WebAppInfo>();

builder.Services.AddUi(apiUrl);

await builder.Build().RunAsync();

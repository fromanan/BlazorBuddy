using MudBlazor.Services;
using Application;
using Application.Interfaces;
using Application.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<ExtensionApp>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddMudServices();
builder.Services.AddScoped<IBrowserService, ExtensionBrowserService>();
builder.Services.AddScoped<IDatabaseService, IndexedDbLibrary>();
builder.Services.AddScoped<IDialogService, DialogService>();
builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<ILayoutService, LayoutService>();
builder.Services.AddScoped<ISessionService, SessionService>();
await builder.Build().RunAsync();

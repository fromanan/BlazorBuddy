using MudBlazor.Services;
using Application.Data;
using Application.Interfaces;
using Application.Services;
using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();
builder.Services.AddMudServices();
builder.Services.AddBlazorContextMenu();
//builder.Services.AddControllers();
//builder.Services.AddLogging();

builder.Services.AddSingleton<WeatherForecastService>();

// Add services to the container
builder.Services.AddScoped<IBrowserService, BrowserService>();
builder.Services.AddScoped<IContextMenuService, ContextMenuService>();
builder.Services.AddSingleton<IDatabaseService, DatabaseService>();
builder.Services.AddScoped<IDialogService, DialogService>();
builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<ILayoutService, LayoutService>();
builder.Services.AddScoped<ISessionService, SessionService>();

string databasePath = DatabaseService.InitializeEnvironment(builder.Configuration);
builder.Services.AddDbContextFactory<RootContext>(_OptionsSetup);

WebApplication app = builder.Build();

// Configure the HTTP request pipeline
if (!app.Environment.IsDevelopment())
{
   app.UseExceptionHandler("/Error");
   // The default HSTS value is 30 days
   // You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts
   app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();

return;

void _OptionsSetup(DbContextOptionsBuilder options)
{
   options.UseSqlite($"Data Source={databasePath};");
}

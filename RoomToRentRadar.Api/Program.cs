using RoomToRentRadar.Api;
using RoomToRentRadar.Api.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddRadarPersistence()
    .AddRadarApplicationServices(builder.Configuration)
    .AddRadarApiDocs();

var app = builder.Build();

app.UsePhotoStaticFiles();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.Run();

public partial class Program;

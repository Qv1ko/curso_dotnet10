var builder = DistributedApplication.CreateBuilder(args);

var sql = builder.AddSqlServer("sql");
var reservasDb = sql.AddDatabase("reservasdb");

var mongo = builder.AddMongoDB("mongo");
var talleresDb = mongo.AddDatabase("talleresdb");

var eventos = builder.AddRabbitMQ("eventos");

var reservas = builder.AddDotnetProject("reservas", "../Talleres.Reservas.Api/Talleres.Reservas.Api.csproj")
    .WithReference(reservasDb).WaitFor(reservasDb)
    .WithReference(eventos).WaitFor(eventos);

var catalogo = builder.AddDotnetProject("catalogo", "../Talleres.Catalogo.Api/Talleres.Catalogo.Api.csproj")
    .WithReference(talleresDb).WaitFor(talleresDb);

builder.AddDotnetProject("avisos", "../Talleres.Avisos.Worker/Talleres.Avisos.Worker.csproj")
    .WithReference(eventos).WaitFor(eventos);

builder.AddDotnetProject("gateway", "../Talleres.Gateway/Talleres.Gateway.csproj")
    .WithReference(reservas)
    .WithReference(catalogo)
    .WithExternalHttpEndpoints();

builder.Build().Run();

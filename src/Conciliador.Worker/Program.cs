using Conciliador.Processamento;

// O Worker só roda o processador. As migrações são da API: ele espera que estejam em dia (ADR 0002).
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddProcessamento(builder.Configuration);

await builder.Build().RunAsync();

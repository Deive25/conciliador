using Conciliador.Api.Conciliacoes;
using Conciliador.Api.Contratos;
using Conciliador.Api.Erros;
using Conciliador.Api.Importacoes;
using Conciliador.Processamento;
using Conciliador.Processamento.Contratos;
using Conciliador.Processamento.Dados;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// O processador só roda dentro da API quando a configuração manda (deploy gratuito, sem Worker separado).
// No Compose, ele roda no Worker, e esta chave fica desligada.
var processadorNaApi = builder.Configuration.GetValue("Processamento:NaApi", false);

// Sem a connection string, a API nem sobe: AddProcessamento diz o que configurar.
builder.Services.AddProcessamento(builder.Configuration, comProcessador: processadorNaApi);

builder.Services.AddHealthChecks().AddDbContextCheck<ConciliadorDbContext>();

builder.Services.AddProblemDetails(opcoes =>
    opcoes.CustomizeProblemDetails = contexto =>
    {
        var titulo = TitulosDeErro.Para(contexto.ProblemDetails.Status ?? contexto.HttpContext.Response.StatusCode);
        if (titulo is not null)
        {
            contexto.ProblemDetails.Title = titulo;
        }
    });

// Validação nativa do .NET 10 para as rotas do 1.3.
builder.Services.AddValidation();

builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// A página (wwwroot) e os exemplos para baixar. A CSP vai só nestes arquivos: o Scalar usa script em linha e as rotas de dados são JSON.
void CabecalhosDaPagina(StaticFileResponseContext contexto) =>
    contexto.Context.Response.Headers.ContentSecurityPolicy = "default-src 'self'";

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = CabecalhosDaPagina });

// Os exemplos vêm do build (um item no .csproj copia exemplos/*.csv para a saída). Sem a pasta, a API sobe do mesmo jeito.
var pastaDosExemplos = Path.Combine(AppContext.BaseDirectory, "exemplos");
if (Directory.Exists(pastaDosExemplos))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(pastaDosExemplos),
        RequestPath = "/exemplos",
        OnPrepareResponse = CabecalhosDaPagina,
    });
}

app.MapOpenApi();
app.MapScalarApiReference();
app.MapHealthChecks("/saude");
app.MapImportacoes();
app.MapContrato();
app.MapConciliacoes();

// Uma API só aplica as migrações, na subida; o Worker apenas espera por elas (ADR 0002).
if (app.Configuration.GetValue("Banco:AplicarMigracoesNaSubida", true))
{
    await using var escopo = app.Services.CreateAsyncScope();
    var banco = escopo.ServiceProvider.GetRequiredService<ConciliadorDbContext>();
    await banco.Database.MigrateAsync();

    // O contrato de exemplo, só se ainda não houver contrato. O Worker não cria (ADR 0002: quem prepara o banco é a API).
    await escopo.ServiceProvider.GetRequiredService<ServicoDoContrato>().CriarExemploSeVazioAsync(CancellationToken.None);
}

app.Run();

// Necessário para o WebApplicationFactory<Program> dos testes de integração.
public partial class Program;

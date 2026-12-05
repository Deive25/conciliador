using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Conciliador.Processamento.Dados;

/// <summary>
/// Usada só pelo <c>dotnet ef</c> (criar migrações). Não conecta no banco e não leva senha:
/// gerar a migração só precisa do provedor e das convenções de nome.
/// </summary>
internal sealed class ConciliadorDbContextFactory : IDesignTimeDbContextFactory<ConciliadorDbContext>
{
    public ConciliadorDbContext CreateDbContext(string[] args)
    {
        var opcoes = new DbContextOptionsBuilder<ConciliadorDbContext>()
            .UseNpgsql("Host=localhost;Database=conciliador")
            .UseSnakeCaseNamingConvention()
            .Options;

        return new ConciliadorDbContext(opcoes);
    }
}

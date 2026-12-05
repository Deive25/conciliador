using Microsoft.EntityFrameworkCore;

namespace Conciliador.Processamento.Dados;

/// <summary>
/// Banco do Conciliador. No 1.1 não há tabelas de domínio: elas entram no 1.3, junto com a fila.
/// </summary>
public class ConciliadorDbContext(DbContextOptions<ConciliadorDbContext> opcoes) : DbContext(opcoes)
{
}

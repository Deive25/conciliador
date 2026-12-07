using Microsoft.EntityFrameworkCore;

namespace Conciliador.Processamento.Dados;

/// <summary>Banco do Conciliador: a fila de trabalhos e as importações (1.3, parte 1).</summary>
public class ConciliadorDbContext(DbContextOptions<ConciliadorDbContext> opcoes) : DbContext(opcoes)
{
    /// <summary>Nome do índice que garante "o mesmo arquivo, uma importação só". O envio confere o nome na violação.</summary>
    public const string IndiceDoArquivo = "ix_importacoes_tipo_sha256";

    public DbSet<Trabalho> Trabalhos => Set<Trabalho>();
    public DbSet<Importacao> Importacoes => Set<Importacao>();

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.Entity<Trabalho>(t =>
        {
            t.ToTable("trabalhos");
            t.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            t.Property(x => x.Situacao).HasConversion<string>().HasMaxLength(20);
        });

        modelo.Entity<Importacao>(i =>
        {
            i.ToTable("importacoes");
            i.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            i.Property(x => x.NomeOriginal).HasMaxLength(255);
            i.Property(x => x.Arquivo).HasMaxLength(100);
            i.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();

            i.HasOne(x => x.Trabalho).WithOne().HasForeignKey<Importacao>(x => x.TrabalhoId);
            i.HasIndex(x => x.TrabalhoId).IsUnique();

            // Só uma importação "viva" por arquivo; uma que falhou não bloqueia o reenvio (ADR 0004).
            i.HasIndex(x => new { x.Tipo, x.Sha256 }, IndiceDoArquivo).IsUnique().HasFilter("NOT falhou");

            // Os erros ficam num jsonb dentro da própria linha: são sempre lidos junto com a importação.
            i.OwnsMany(x => x.Erros, e => e.ToJson());
        });
    }
}

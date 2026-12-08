using Microsoft.EntityFrameworkCore;

namespace Conciliador.Processamento.Dados;

/// <summary>Banco do Conciliador: a fila de trabalhos, as importações e as vendas e parcelas gravadas (1.3), o contrato e as conciliações (1.4).</summary>
public class ConciliadorDbContext(DbContextOptions<ConciliadorDbContext> opcoes) : DbContext(opcoes)
{
    /// <summary>Nome do índice que garante "o mesmo arquivo, uma importação só". O envio confere o nome na violação.</summary>
    public const string IndiceDoArquivo = "ix_importacoes_tipo_sha256";

    public DbSet<Trabalho> Trabalhos => Set<Trabalho>();
    public DbSet<Importacao> Importacoes => Set<Importacao>();

    public DbSet<VendaGravada> Vendas => Set<VendaGravada>();
    public DbSet<ParcelaGravada> Parcelas => Set<ParcelaGravada>();

    public DbSet<CondicaoGravada> Condicoes => Set<CondicaoGravada>();
    public DbSet<ConciliacaoGravada> Conciliacoes => Set<ConciliacaoGravada>();
    public DbSet<DivergenciaGravada> Divergencias => Set<DivergenciaGravada>();

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        // Os enums vão como texto, legíveis no psql. As datas dos arquivos são horários locais, gravados como vieram
        // (timestamp sem fuso, spec §4.1): sem isso o Npgsql usaria timestamptz.
        modelo.Entity<VendaGravada>(v =>
        {
            v.ToTable("vendas");
            v.HasKey(x => x.IdVenda);
            v.Property(x => x.IdVenda).HasMaxLength(40);
            v.Property(x => x.DataHora).HasColumnType("timestamp without time zone");
            v.Property(x => x.Valor).HasColumnType("numeric(14,2)");
            v.Property(x => x.Forma).HasConversion<string>().HasMaxLength(20);
            v.Property(x => x.Bandeira).HasConversion<string>().HasMaxLength(20);
            v.Property(x => x.Situacao).HasConversion<string>().HasMaxLength(20);
            v.HasOne<Importacao>().WithMany().HasForeignKey(x => x.ImportacaoId).OnDelete(DeleteBehavior.Restrict);
            v.HasIndex(x => x.ImportacaoId);
        });

        modelo.Entity<ParcelaGravada>(p =>
        {
            p.ToTable("parcelas");
            p.HasKey(x => new { x.Nsu, x.Parcela });
            p.Property(x => x.Autorizacao).HasMaxLength(6);
            p.Property(x => x.DataHoraVenda).HasColumnType("timestamp without time zone");
            p.Property(x => x.Bandeira).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.Modalidade).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.FinalCartao).HasMaxLength(4);
            p.Property(x => x.ValorBruto).HasColumnType("numeric(14,2)");
            p.Property(x => x.Taxa).HasColumnType("numeric(14,2)");
            p.Property(x => x.ValorLiquido).HasColumnType("numeric(14,2)");
            p.Property(x => x.Situacao).HasConversion<string>().HasMaxLength(20);
            p.HasOne<Importacao>().WithMany().HasForeignKey(x => x.ImportacaoId).OnDelete(DeleteBehavior.Restrict);
            p.HasIndex(x => x.ImportacaoId);
        });

        modelo.Entity<CondicaoGravada>(c =>
        {
            c.ToTable("condicoes_contrato");
            c.HasKey(x => new { x.Bandeira, x.Faixa });
            c.Property(x => x.Bandeira).HasConversion<string>().HasMaxLength(20);
            c.Property(x => x.Faixa).HasConversion<string>().HasMaxLength(20);
            c.Property(x => x.Taxa).HasColumnType("numeric(5,2)");
        });

        modelo.Entity<ConciliacaoGravada>(c =>
        {
            c.ToTable("conciliacoes");
            c.Property(x => x.Resumo).HasColumnType("jsonb");
            c.HasOne(x => x.Trabalho).WithOne().HasForeignKey<ConciliacaoGravada>(x => x.TrabalhoId);
            c.HasIndex(x => x.TrabalhoId).IsUnique();
        });

        modelo.Entity<DivergenciaGravada>(d =>
        {
            d.ToTable("divergencias");
            d.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(30);
            d.Property(x => x.IdVenda).HasMaxLength(40);
            d.Property(x => x.Valor).HasColumnType("numeric(14,2)");
            d.Property(x => x.Detalhe).HasColumnType("jsonb");
            d.HasOne<ConciliacaoGravada>().WithMany().HasForeignKey(x => x.ConciliacaoId).OnDelete(DeleteBehavior.Cascade);
            d.HasIndex(x => new { x.ConciliacaoId, x.Tipo });
        });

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

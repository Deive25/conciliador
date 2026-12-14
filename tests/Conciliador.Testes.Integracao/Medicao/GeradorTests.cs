using System.Text.RegularExpressions;
using Conciliador.Dominio.Conciliacoes;
using Conciliador.Dominio.Contratos;
using Conciliador.Dominio.Recebiveis;
using Conciliador.Dominio.Vendas;
using Conciliador.Medicao.Execucao;
using Conciliador.Medicao.Gerador;

namespace Conciliador.Testes.Integracao.Medicao;

/// <summary>O gerador de arquivos com gabarito (plano do 1.6, tarefa 1). Nenhum destes testes usa o container.</summary>
public sealed partial class GeradorTests
{
    private const int Vendas = 2000;
    private const int Parcelas = 3000;

    private static CancellationToken Parada => TestContext.Current.CancellationToken;

    private static OpcoesDoGerador Opcoes(int semente = 42, int vendas = Vendas, int parcelas = Parcelas) =>
        new() { Vendas = vendas, Parcelas = parcelas, Semente = semente };

    private static (List<Venda> Vendas, List<Parcela> Parcelas) Ler(ResultadoDaGeracao geracao)
    {
        var vendas = new List<Venda>();
        using (var arquivo = File.OpenRead(geracao.CaminhoDasVendas))
        {
            foreach (var linha in LeitorDeVendas.LerAsync(arquivo, Parada).ToBlockingEnumerable(Parada))
            {
                Assert.True(linha.Erros.Count == 0, $"Linha {linha.Linha} das vendas: {string.Join(" | ", linha.Erros.Select(e => e.Mensagem))}");
                vendas.Add(linha.Registro!);
            }
        }

        var parcelas = new List<Parcela>();
        using (var arquivo = File.OpenRead(geracao.CaminhoDosRecebiveis))
        {
            foreach (var linha in LeitorDeRecebiveis.LerAsync(arquivo, Parada).ToBlockingEnumerable(Parada))
            {
                Assert.True(linha.Erros.Count == 0, $"Linha {linha.Linha} dos recebíveis: {string.Join(" | ", linha.Erros.Select(e => e.Mensagem))}");
                parcelas.Add(linha.Registro!);
            }
        }

        return (vendas, parcelas);
    }

    private static ResultadoDaConciliacao ConciliarNoDominio(OpcoesDoGerador opcoes, List<Venda> vendas, List<Parcela> parcelas)
    {
        var ultimoDia = new DateOnly(opcoes.Mes.Year, opcoes.Mes.Month, DateTime.DaysInMonth(opcoes.Mes.Year, opcoes.Mes.Month));
        return Conciliacao.Executar(new Periodo(opcoes.Mes, ultimoDia), vendas, parcelas, Contrato.Exemplo, ToleranciasDoCasamento.Padrao);
    }

    [Fact]
    public void Mesma_semente_mesmos_bytes()
    {
        using var pasta = new PastaTemporaria();
        var a = GeradorDeArquivos.Gerar(Opcoes(), pasta.Subpasta("a"));
        var b = GeradorDeArquivos.Gerar(Opcoes(), pasta.Subpasta("b"));

        foreach (var (x, y) in new[]
        {
            (a.CaminhoDasVendas, b.CaminhoDasVendas),
            (a.CaminhoDosRecebiveis, b.CaminhoDosRecebiveis),
            (a.CaminhoDoGabarito, b.CaminhoDoGabarito),
            (a.CaminhoDoResumo, b.CaminhoDoResumo),
        })
        {
            Assert.Equal(File.ReadAllBytes(x), File.ReadAllBytes(y));
        }
    }

    [Fact]
    public void Semente_diferente_arquivos_diferentes()
    {
        using var pasta = new PastaTemporaria();
        var a = GeradorDeArquivos.Gerar(Opcoes(semente: 42), pasta.Subpasta("a"));
        var b = GeradorDeArquivos.Gerar(Opcoes(semente: 43), pasta.Subpasta("b"));

        Assert.NotEqual(File.ReadAllBytes(a.CaminhoDasVendas), File.ReadAllBytes(b.CaminhoDasVendas));
        Assert.NotEqual(File.ReadAllBytes(a.CaminhoDosRecebiveis), File.ReadAllBytes(b.CaminhoDosRecebiveis));
        Assert.NotEqual(File.ReadAllBytes(a.CaminhoDoGabarito), File.ReadAllBytes(b.CaminhoDoGabarito));
    }

    [Fact]
    public void Contagens_exatas()
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(Opcoes(), pasta.Caminho);

        // Menos o cabeçalho.
        Assert.Equal(Vendas, File.ReadAllLines(geracao.CaminhoDasVendas).Length - 1);
        Assert.Equal(Parcelas, File.ReadAllLines(geracao.CaminhoDosRecebiveis).Length - 1);

        // O gabarito tem o cabeçalho do CSV da API (sem a descrição) e uma linha por divergência.
        var linhasDoGabarito = File.ReadAllLines(geracao.CaminhoDoGabarito);
        Assert.Equal("tipo;data;id_venda;nsus;valor", linhasDoGabarito[0].TrimStart('﻿'));
        Assert.Equal(geracao.Gabarito.Linhas.Count, linhasDoGabarito.Length - 1);

        // Com outras contagens também fecha.
        var outra = GeradorDeArquivos.Gerar(Opcoes(vendas: 1234, parcelas: 2500), pasta.Subpasta("outra"));
        Assert.Equal(1234, File.ReadAllLines(outra.CaminhoDasVendas).Length - 1);
        Assert.Equal(2500, File.ReadAllLines(outra.CaminhoDosRecebiveis).Length - 1);
    }

    [Fact]
    public void Arquivos_gerados_leem_sem_erro()
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(Opcoes(), pasta.Caminho);

        var (vendas, parcelas) = Ler(geracao);

        Assert.Equal(Vendas, vendas.Count);
        Assert.Equal(Parcelas, parcelas.Count);
        Assert.Equal(Vendas, vendas.Select(v => v.IdVenda).Distinct().Count());
        Assert.Equal(Parcelas, parcelas.Select(p => (p.Nsu, p.Numero)).Distinct().Count());
    }

    [Theory]
    [InlineData(42)]
    [InlineData(7)]
    [InlineData(2026)]
    public void Gabarito_confere_no_dominio(int semente)
    {
        using var pasta = new PastaTemporaria();
        var opcoes = Opcoes(semente);
        var geracao = GeradorDeArquivos.Gerar(opcoes, pasta.Caminho);
        var (vendas, parcelas) = Ler(geracao);

        var resultado = ConciliarNoDominio(opcoes, vendas, parcelas);

        var esperado = geracao.Gabarito.Linhas.Select(l => l.ComoTexto()).Order(StringComparer.Ordinal).ToList();
        var obtido = resultado.Divergencias
            .Select(d => LinhaDoGabarito.Formatar(d.Tipo, d.Data, d.IdVenda, d.Nsus, d.Valor))
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(esperado, obtido);
        Assert.Empty(ConferenciaDoResumo.Diferencas(geracao.Gabarito.Resumo, resultado.Resumo));
    }

    [Theory]
    [InlineData(42)]
    [InlineData(7)]
    public void Todos_os_casos_aparecem(int semente)
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(Opcoes(semente), pasta.Caminho);

        var porTipo = geracao.Gabarito.Linhas.GroupBy(l => l.Tipo).ToDictionary(g => g.Key, g => g.Count());

        foreach (var tipo in Enum.GetValues<TipoDeDivergencia>())
        {
            Assert.True(porTipo.GetValueOrDefault(tipo) >= 1, $"Nenhuma divergência do tipo {tipo}.");
        }

        // O resumo esperado também traz os nove tipos, com as mesmas contagens.
        Assert.Equal(
            Enum.GetValues<TipoDeDivergencia>().Select(t => porTipo.GetValueOrDefault(t)),
            geracao.Gabarito.Resumo.Divergencias.Select(t => t.Quantidade));
    }

    [Fact]
    public void Identificadores_e_horarios_seguem_o_combinado()
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(Opcoes(), pasta.Caminho);
        var (vendas, parcelas) = Ler(geracao);

        foreach (var venda in vendas)
        {
            Assert.Matches(IdDeVenda(), venda.IdVenda);
            Assert.Equal(0, venda.DataHora.Second);
            Assert.InRange(venda.DataHora.TimeOfDay, TimeSpan.FromHours(8), new TimeSpan(21, 59, 0));
            Assert.Equal((2026, 11), (venda.DataHora.Year, venda.DataHora.Month));
            if (venda.Nsu is { } nsu)
            {
                Assert.InRange(nsu, 202_611_000_001L, 202_611_999_999L);
            }
        }

        foreach (var parcela in parcelas)
        {
            Assert.InRange(parcela.Nsu, 202_611_000_001L, 202_611_999_999L);
            Assert.InRange(parcela.DataHoraVenda.TimeOfDay, TimeSpan.FromHours(8), new TimeSpan(21, 59, 59));
        }

        // A transação fica no mesmo minuto da venda de mesmo NSU.
        var porNsu = parcelas.GroupBy(p => p.Nsu).ToDictionary(g => g.Key, g => g.First().DataHoraVenda);
        foreach (var venda in vendas.Where(v => v.Nsu is not null && porNsu.ContainsKey(v.Nsu.Value)))
        {
            var transacao = porNsu[venda.Nsu!.Value];
            Assert.Equal(venda.DataHora, new DateTime(transacao.Year, transacao.Month, transacao.Day, transacao.Hour, transacao.Minute, 0));
        }
    }

    [Fact]
    public void Valores_reservados_terminam_diferente_dos_precos_comuns_e_nao_se_repetem()
    {
        using var pasta = new PastaTemporaria();
        var geracao = GeradorDeArquivos.Gerar(Opcoes(vendas: 20_000, parcelas: 30_000), pasta.Caminho);

        var reservados = geracao.Gabarito.Linhas
            .Where(l => l.Tipo is TipoDeDivergencia.VendaSemPagamento or TipoDeDivergencia.PagamentoSemVenda)
            .Select(l => (long)(l.Valor * 100))
            .ToList();

        Assert.True(reservados.Count > 50);
        Assert.All(reservados, centavos => Assert.DoesNotContain((int)(centavos % 100), new[] { 0, 50, 90, 99 }));
        Assert.Equal(reservados.Count, reservados.Distinct().Count());
    }

    [Fact]
    public void Opcoes_impossiveis_dao_mensagem_clara()
    {
        // Menos parcelas que transações.
        var poucas = new OpcoesDoGerador { Vendas = 2000, Parcelas = 100 }.Validar();
        Assert.Contains(poucas, m => m.Contains("parcelas", StringComparison.Ordinal) && m.Contains("entre", StringComparison.Ordinal));

        // Mais de 12 parcelas por transação.
        var demais = new OpcoesDoGerador { Vendas = 2000, Parcelas = 100_000 }.Validar();
        Assert.Contains(demais, m => m.Contains("parcelas", StringComparison.Ordinal) && m.Contains("entre", StringComparison.Ordinal));

        // Mais de 999.999 transações num mês: o NSU só tem seis dígitos de sequência.
        var gigante = new OpcoesDoGerador { Vendas = 1_100_000, Parcelas = 1_500_000 }.Validar();
        Assert.Contains(gigante, m => m.Contains("999.999", StringComparison.Ordinal));

        Assert.Contains(new OpcoesDoGerador { Vendas = 0 }.Validar(), m => m.Contains("vendas", StringComparison.Ordinal));
        Assert.Contains(new OpcoesDoGerador { Mes = new DateOnly(2026, 11, 5) }.Validar(), m => m.Contains("mês", StringComparison.Ordinal));
        Assert.Empty(new OpcoesDoGerador().Validar());
        Assert.Throws<ArgumentException>(() => GeradorDeArquivos.Gerar(new OpcoesDoGerador { Vendas = 2000, Parcelas = 100 }, Path.GetTempPath()));
    }

    [GeneratedRegex(@"^V-202611-\d{6}$")]
    private static partial Regex IdDeVenda();
}

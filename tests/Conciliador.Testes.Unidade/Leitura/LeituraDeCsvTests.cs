using System.Text;

using Conciliador.Dominio.Leitura;
using Conciliador.Dominio.Vendas;

namespace Conciliador.Testes.Unidade.Leitura;

/// <summary>
/// Testes da parte comum aos dois leitores (BOM, aspas, linhas em branco, cabeçalho, UTF-8 e campos gigantes).
/// Usam o leitor de vendas, que tem o separador ";".
/// </summary>
public class LeituraDeCsvTests
{
    private static readonly string Linha = LeitorDeVendasTests.Linha();

    private static Task<List<LinhaLida<Venda>>> LerTexto(string texto, bool comBom = false)
        => Leituras.Juntar(LeitorDeVendas.LerAsync(Leituras.Fluxo(texto, comBom)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bom_e_aceito_com_ou_sem(bool comBom)
    {
        var lidas = await LerTexto($"{Leituras.CabecalhoDeVendas}\n{Linha}\n", comBom);

        var lida = Assert.Single(lidas);
        Assert.Empty(lida.Erros);
        Assert.Equal(2, lida.Linha);
        Assert.Equal("V-1", lida.Registro!.IdVenda);
    }

    [Fact]
    public async Task Campo_entre_aspas_aceita_milhar_e_separador_dentro()
    {
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n" +
            "\"V;1\";03/11/2026 09:15;\"1.250,00\";credito;VISA;3;;concluida\n" +
            "\"V-\"\"2\"\"\";03/11/2026 09:15;150,00;debito;ELO;1;;concluida\n");

        Assert.Equal(2, lidas.Count);
        Assert.All(lidas, l => Assert.Empty(l.Erros));
        Assert.Equal("V;1", lidas[0].Registro!.IdVenda);
        Assert.Equal(1250.00m, lidas[0].Registro!.Valor);
        Assert.Equal("V-\"2\"", lidas[1].Registro!.IdVenda);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Linhas_em_branco_contam_na_numeracao(string quebra)
    {
        // linha 1 cabeçalho; 2 em branco; 3 válida; 4 só com espaços; 5 em branco; 6 com erro; 7 válida; 8 e 9 em branco.
        var ruim = LeitorDeVendasTests.Linha(id: "V-6", valor: "abc");
        var texto = string.Join(
            quebra,
            [Leituras.CabecalhoDeVendas, "", LeitorDeVendasTests.Linha(id: "V-3"), "   ", "", ruim, LeitorDeVendasTests.Linha(id: "V-7"), "", ""]);

        var lidas = await LerTexto(texto);

        Assert.Equal([3, 6, 7], lidas.Select(l => l.Linha));
        Assert.Equal(6, Assert.Single(lidas[1].Erros).Linha);
        Assert.Equal("V-3", lidas[0].Registro!.IdVenda);
        Assert.Equal("V-7", lidas[2].Registro!.IdVenda);
    }

    [Fact]
    public async Task Numero_da_linha_certo_com_bom_e_linhas_em_branco()
    {
        var texto = $"{Leituras.CabecalhoDeVendas}\n\n\n{LeitorDeVendasTests.Linha(id: "V-4")}\n\n{LeitorDeVendasTests.Linha(id: "V-6", forma: "boleto")}\n";

        var lidas = await LerTexto(texto, comBom: true);

        Assert.Equal([4, 6], lidas.Select(l => l.Linha));
        Assert.Equal(6, Assert.Single(lidas[1].Erros).Linha);
    }

    [Fact]
    public async Task Campo_entre_aspas_com_quebra_de_linha_conta_as_linhas_fisicas()
    {
        // linha 1 cabeçalho; 2 a 4 a primeira venda (o id tem uma quebra e uma linha em branco dentro das aspas);
        // 5 em branco; 6 uma venda com erro.
        var texto = $"{Leituras.CabecalhoDeVendas}\n" +
                    "\"V-\n\n1\";03/11/2026 09:15;150,00;credito;VISA;1;;concluida\n" +
                    "\n" +
                    $"{LeitorDeVendasTests.Linha(id: "V-6", valor: "x")}\n";

        var lidas = await LerTexto(texto);

        Assert.Equal(2, lidas.Count);
        Assert.Equal(2, lidas[0].Linha);
        Assert.Empty(lidas[0].Erros);
        Assert.Equal("V-\n\n1", lidas[0].Registro!.IdVenda);
        Assert.Equal(6, lidas[1].Linha);
        Assert.Equal(6, Assert.Single(lidas[1].Erros).Linha);
    }

    [Theory]
    [InlineData("a;b;c")]
    [InlineData("a;b;c;d;e;f;g;h;i")]
    public async Task Numero_de_colunas_errado_da_um_erro_da_linha_e_a_leitura_continua(string linhaRuim)
    {
        var lidas = await LerTexto($"{Leituras.CabecalhoDeVendas}\n{linhaRuim}\n{Linha}\n");

        Assert.Equal(2, lidas.Count);
        var erro = Assert.Single(lidas[0].Erros);
        Assert.Null(lidas[0].Registro);
        Assert.Equal(2, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.Contains("8 colunas", erro.Mensagem);
        Assert.Empty(lidas[1].Erros);
        Assert.Equal(3, lidas[1].Linha);
    }

    [Theory]
    [InlineData("id_venda;data_hora;valor;forma;bandeira;parcelas;nsu")] // falta a última coluna
    [InlineData("data_hora;id_venda;valor;forma;bandeira;parcelas;nsu;situacao")] // ordem trocada
    [InlineData("ID_VENDA;data_hora;valor;forma;bandeira;parcelas;nsu;situacao")] // maiúsculas
    [InlineData("id;data;valor;forma;bandeira;parcelas;nsu;situacao")] // outros nomes
    [InlineData("V-1;03/11/2026 09:15;150,00;credito;VISA;1;100001;concluida")] // sem cabeçalho
    public async Task Cabecalho_errado_ou_ausente_da_um_erro_so_e_para(string cabecalho)
    {
        var lidas = await LerTexto($"{cabecalho}\n{Linha}\n{Linha}\n");

        var lida = Assert.Single(lidas);
        Assert.Null(lida.Registro);
        var erro = Assert.Single(lida.Erros);
        Assert.Equal(1, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.StartsWith("Cabeçalho inválido.", erro.Mensagem);
        Assert.Contains(Leituras.CabecalhoDeVendas, erro.Mensagem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("   \r\n  \r\n")]
    public async Task Arquivo_vazio_da_um_erro_e_para(string texto)
    {
        var lidas = await LerTexto(texto);

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Equal("O arquivo está vazio. Ele precisa ter o cabeçalho e ao menos uma venda.", erro.Mensagem);
        Assert.Null(erro.Coluna);
    }

    [Fact]
    public async Task So_o_cabecalho_nao_da_erro_e_nao_devolve_linhas()
        => Assert.Empty(await LerTexto($"{Leituras.CabecalhoDeVendas}\n"));

    [Fact]
    public async Task Cabecalho_com_bom_e_aceito()
        => Assert.Empty(await LerTexto($"{Leituras.CabecalhoDeVendas}", comBom: true));

    [Fact]
    public async Task Separador_trocado_da_uma_mensagem_so_no_cabecalho()
    {
        var comVirgula = Leituras.CabecalhoDeVendas.Replace(';', ',');
        var lidas = await LerTexto($"{comVirgula}\n{Linha.Replace(';', ',')}\n{Linha.Replace(';', ',')}\n");

        var lida = Assert.Single(lidas);
        var erro = Assert.Single(lida.Erros);
        Assert.Equal(1, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.Equal("O separador deste arquivo é a vírgula, mas o arquivo de vendas usa ponto e vírgula (;). Salve o arquivo com ; entre as colunas.", erro.Mensagem);
    }

    [Fact]
    public async Task Arquivo_trocado_da_cabecalho_invalido_com_o_esperado()
    {
        var lidas = await LerTexto($"{Leituras.CabecalhoDeRecebiveis}\n");

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Equal(
            $"Cabeçalho inválido. Esperado: {Leituras.CabecalhoDeVendas}. Confira se este é o arquivo de vendas e se o separador é ;.",
            erro.Mensagem);
    }

    [Fact]
    public async Task Bytes_em_windows_1252_param_com_a_mensagem_do_excel()
    {
        var latin1 = Encoding.Latin1;
        var bytes = latin1.GetBytes($"{Leituras.CabecalhoDeVendas}\n{LeitorDeVendasTests.Linha(id: "Café-ção")}\n{Linha}\n");

        var lidas = await Leituras.Juntar(LeitorDeVendas.LerAsync(new MemoryStream(bytes), TestContext.Current.CancellationToken));

        var ultima = lidas[^1];
        Assert.Null(ultima.Registro);
        var erro = Assert.Single(ultima.Erros);
        Assert.Equal("O arquivo não está em UTF-8. No Excel, salve como \"CSV UTF-8\".", erro.Mensagem);
        Assert.Null(erro.Coluna);
        // Nenhuma letra trocada por � passa em silêncio.
        Assert.All(lidas, l => Assert.DoesNotContain("�", l.Registro?.IdVenda ?? ""));
    }


    [Fact]
    public async Task Arquivo_em_utf16_cai_na_mensagem_de_utf8()
    {
        // "Texto Unicode" do Excel é UTF-16 com BOM: não é aceito, e a mensagem diz como salvar certo.
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes($"{Leituras.CabecalhoDeVendas}\n{Linha}\n")).ToArray();

        var lidas = await Leituras.Juntar(LeitorDeVendas.LerAsync(new MemoryStream(bytes), TestContext.Current.CancellationToken));

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Contains("não está em UTF-8", erro.Mensagem);
    }
    [Fact]
    public async Task Letras_acentuadas_em_utf8_sao_lidas()
    {
        var lidas = await LerTexto($"{Leituras.CabecalhoDeVendas}\n{LeitorDeVendasTests.Linha(id: "Café-ção")}\n");

        Assert.Equal("Café-ção", Assert.Single(lidas).Registro!.IdVenda);
    }

    [Fact]
    public async Task Campo_gigante_para_com_erro_e_nao_le_o_resto()
    {
        var gigante = new string('x', 1001);
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n{Linha}\n\n{LeitorDeVendasTests.Linha(id: gigante)}\n{Linha}\n");

        Assert.Equal(2, lidas.Count);
        Assert.Empty(lidas[0].Erros);
        var erro = Assert.Single(lidas[1].Erros);
        Assert.Equal(3, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.Equal("A partir desta linha, há um campo com mais de 1.000 caracteres. Confira as aspas (podem estar abertas e sem fechamento), o separador (;) e se o arquivo tem uma linha por venda.", erro.Mensagem);
    }

    [Fact]
    public async Task Aspas_abertas_e_nunca_fechadas_apontam_a_linha_onde_abriram()
    {
        var linhas = new List<string>
        {
            Leituras.CabecalhoDeVendas,
            LeitorDeVendasTests.Linha(id: "V-1"),
            "\"V-2;03/11/2026 09:15;10,00;pix;;1;;concluida",
        };
        linhas.AddRange(Enumerable.Range(0, 100).Select(i => LeitorDeVendasTests.Linha(id: $"V-{i + 3}")));

        var lidas = await LerTexto(string.Join('\n', linhas) + "\n");

        Assert.Equal(2, lidas.Count);
        Assert.Empty(lidas[0].Erros);
        var erro = Assert.Single(lidas[1].Erros);
        Assert.Equal(3, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.StartsWith("A partir desta linha, há um campo com mais de 1.000 caracteres. Confira as aspas", erro.Mensagem);
    }

    [Fact]
    public async Task Campo_de_1000_caracteres_ainda_e_lido_e_so_falha_na_regra_da_coluna()
    {
        var lidas = await LerTexto($"{Leituras.CabecalhoDeVendas}\n{LeitorDeVendasTests.Linha(id: new string('x', 1000))}\n{Linha}\n");

        Assert.Equal(2, lidas.Count);
        Assert.Equal("id_venda", Assert.Single(lidas[0].Erros).Coluna);
        Assert.Empty(lidas[1].Erros);
    }

    [Fact(Timeout = 5000)]
    public async Task Campo_sem_fim_para_com_erro()
    {
        var fluxo = new FluxoSemFim(Leituras.CabecalhoDeVendas + "\n" + "V-1;", "a");

        var lidas = await Leituras.Juntar(LeitorDeVendas.LerAsync(fluxo, TestContext.Current.CancellationToken));

        var erro = Assert.Single(Assert.Single(lidas).Erros);
        Assert.Equal(2, erro.Linha);
        Assert.Contains("mais de 1.000 caracteres", erro.Mensagem);
        // A memória não cresce: parou depois de alguns milhares de bytes, e não dos 64 MB do limite do fluxo.
        Assert.True(fluxo.BytesLidos < 100_000, $"Leu {fluxo.BytesLidos} bytes.");
    }

    [Fact]
    public async Task Aspas_no_meio_de_um_campo_da_erro_naquela_linha_e_continua()
    {
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-\"12")}\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-3")}\n");

        Assert.Equal(2, lidas.Count);
        var erro = Assert.Single(lidas[0].Erros);
        Assert.Equal(2, erro.Linha);
        Assert.Null(erro.Coluna);
        Assert.StartsWith("Aspas mal colocadas", erro.Mensagem);
        Assert.Empty(lidas[1].Erros);
        Assert.Equal(3, lidas[1].Linha);
    }

    [Fact]
    public async Task Texto_depois_das_aspas_de_fechamento_da_erro_naquela_linha_e_continua()
    {
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n" +
            "\"V-12\"x;03/11/2026 09:15;150,00;credito;VISA;1;;concluida\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-3")}\n");

        Assert.Equal(2, lidas.Count);
        Assert.StartsWith("Aspas mal colocadas", Assert.Single(lidas[0].Erros).Mensagem);
        Assert.Empty(lidas[1].Erros);
    }

    [Fact]
    public async Task Aspas_sem_fechar_dao_erro_na_linha_onde_abriram_e_nao_lancam_excecao()
    {
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n" +
            $"{Linha}\n" +
            "\"V-12;03/11/2026 09:15;150,00;credito;VISA;1;;concluida\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-4")}\n");

        Assert.Equal(2, lidas.Count);
        Assert.Empty(lidas[0].Erros);
        var erro = Assert.Single(lidas[1].Erros);
        Assert.Equal(3, erro.Linha);
        Assert.StartsWith("Aspas mal colocadas", erro.Mensagem);
    }

    [Fact]
    public async Task A_leitura_continua_depois_de_um_erro_e_reporta_todas_as_linhas()
    {
        var lidas = await LerTexto(
            $"{Leituras.CabecalhoDeVendas}\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-2")}\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-3", valor: "x")}\n" +
            $"{LeitorDeVendasTests.Linha(id: "V-4")}\n");

        Assert.Equal([2, 3, 4], lidas.Select(l => l.Linha));
        Assert.Equal(["V-2", null, "V-4"], lidas.Select(l => l.Registro?.IdVenda));
    }

    [Fact]
    public async Task Cancelamento_interrompe_a_leitura()
    {
        using var cancelamento = new CancellationTokenSource();
        await cancelamento.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await Leituras.Juntar(LeitorDeVendas.LerAsync(Leituras.Fluxo($"{Leituras.CabecalhoDeVendas}\n{Linha}\n"), cancelamento.Token)));
    }
}

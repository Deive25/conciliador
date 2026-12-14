namespace Conciliador.Processamento.Importacoes;

/// <summary>
/// O SQL do importador. Nenhum valor do arquivo entra no texto: as linhas chegam por <c>COPY</c> numa tabela
/// temporária, e as regras de conjunto e a gravação rodam dentro do banco. O único parâmetro é <c>@importacao_id</c>.
/// </summary>
internal static class SqlDoImportador
{
    /// <summary>Chave da trava consultiva de quem grava vendas (valor fixo e arbitrário, só não pode se repetir).</summary>
    public const long ChaveDaTravaDeVendas = 2026_0001;

    /// <summary>Chave da trava consultiva de quem grava parcelas.</summary>
    public const long ChaveDaTravaDeParcelas = 2026_0002;

    /// <summary>
    /// Os comandos da gravação de um tipo, na ordem em que rodam, depois de <c>SELECT pg_advisory_xact_lock(Chave)</c>.
    /// A trava serializa as gravações do mesmo tipo e solta sozinha no <c>COMMIT</c> ou no <c>ROLLBACK</c>. No
    /// <c>READ COMMITTED</c> cada comando tira um retrato novo, então depois da trava ele já vê o que a importação anterior
    /// gravou: não há duas gravações vendo a mesma chave como "nova" e, sem corrida, o <c>ON CONFLICT</c> não é preciso
    /// (ele custava uma sonda no índice por linha). A regra "a mais nova vence" é o <c>importacao_id &lt; @importacao_id</c>.
    /// <list type="number">
    /// <item><c>Contar</c>: lidas, novas (a chave não existe) e atualizadas (existe, é de importação mais velha e mudou).
    /// Sem mudança é o resto: as iguais e as ignoradas (de uma importação mais nova).</item>
    /// <item><c>Atualizar</c>: regrava as linhas existentes de importação mais velha, mesmo com valores iguais, para a mais nova ficar dona.</item>
    /// <item><c>Inserir</c>: grava as chaves que ainda não existem.</item>
    /// </list>
    /// </summary>
    public sealed record SqlDeGravacao(long Chave, string Contar, string Atualizar, string Inserir);

    public const string CriarTabelaDeErros = """
        CREATE TEMP TABLE erros_do_conjunto (
            linha integer NOT NULL,
            coluna text NOT NULL,
            mensagem text NOT NULL
        ) ON COMMIT DROP
        """;

    public const string ContarErrosDoConjunto = "SELECT count(*) FROM erros_do_conjunto";

    public const string LerErrosDoConjunto = """
        SELECT linha, coluna, mensagem
        FROM erros_do_conjunto
        ORDER BY linha, coluna, mensagem
        LIMIT 100
        """;

    // ---------------------------------------------------------------- vendas

    public const string CriarTemporariaDeVendas = """
        CREATE TEMP TABLE vendas_importadas (
            linha integer NOT NULL,
            id_venda varchar(40) NOT NULL,
            data_hora timestamp NOT NULL,
            valor numeric(14,2) NOT NULL,
            forma text NOT NULL,
            bandeira text NULL,
            parcelas integer NOT NULL,
            nsu bigint NULL,
            situacao text NOT NULL
        ) ON COMMIT DROP
        """;

    public const string CopiarVendas =
        "COPY vendas_importadas (linha, id_venda, data_hora, valor, forma, bandeira, parcelas, nsu, situacao) FROM STDIN (FORMAT BINARY)";

    public const string ConjuntoDeVendas = """
        INSERT INTO erros_do_conjunto (linha, coluna, mensagem)
        SELECT v.linha,
               'id_venda',
               'O id_venda ' || v.id_venda || ' já aparece na linha ' || p.primeira
                   || ': cada venda deve ter um id_venda único no arquivo.'
        FROM vendas_importadas v
        JOIN (SELECT id_venda, min(linha) AS primeira FROM vendas_importadas GROUP BY id_venda) p
            ON p.id_venda = v.id_venda
        WHERE v.linha > p.primeira
        """;

    /// <summary>
    /// A gravação das vendas, em três comandos sob a trava consultiva (ver <see cref="SqlDeGravacao"/>). O <c>ORDER BY</c>
    /// do <c>INSERT</c> ficou só para a gravação sair em ordem de chave (o índice recebe as chaves em sequência): contra
    /// <i>deadlock</i> ele não é mais necessário, porque a trava serializa quem grava.
    /// </summary>
    public static readonly SqlDeGravacao GravarVendas = new(
        ChaveDaTravaDeVendas,
        Contar: """
            SELECT count(*) AS lidas,
                   count(*) FILTER (WHERE v.id_venda IS NULL) AS novas,
                   count(*) FILTER (WHERE v.importacao_id < @importacao_id
                       AND (v.data_hora, v.valor, v.forma, v.bandeira, v.parcelas, v.nsu, v.situacao)
                           IS DISTINCT FROM (t.data_hora, t.valor, t.forma, t.bandeira, t.parcelas, t.nsu, t.situacao)) AS atualizadas
            FROM vendas_importadas t
            LEFT JOIN vendas v ON v.id_venda = t.id_venda
            """,
        Atualizar: """
            UPDATE vendas v SET
                data_hora = t.data_hora,
                valor = t.valor,
                forma = t.forma,
                bandeira = t.bandeira,
                parcelas = t.parcelas,
                nsu = t.nsu,
                situacao = t.situacao,
                importacao_id = @importacao_id
            FROM vendas_importadas t
            WHERE v.id_venda = t.id_venda AND v.importacao_id < @importacao_id
            """,
        Inserir: """
            INSERT INTO vendas (id_venda, data_hora, valor, forma, bandeira, parcelas, nsu, situacao, importacao_id)
            SELECT t.id_venda, t.data_hora, t.valor, t.forma, t.bandeira, t.parcelas, t.nsu, t.situacao, @importacao_id
            FROM vendas_importadas t
            WHERE NOT EXISTS (SELECT 1 FROM vendas v WHERE v.id_venda = t.id_venda)
            ORDER BY t.id_venda
            """);

    // ------------------------------------------------------------- parcelas

    public const string CriarTemporariaDeParcelas = """
        CREATE TEMP TABLE parcelas_importadas (
            linha integer NOT NULL,
            nsu bigint NOT NULL,
            autorizacao varchar(6) NOT NULL,
            data_hora_venda timestamp NOT NULL,
            bandeira text NOT NULL,
            modalidade text NOT NULL,
            parcela integer NOT NULL,
            total_parcelas integer NOT NULL,
            final_cartao varchar(4) NOT NULL,
            valor_bruto numeric(14,2) NOT NULL,
            taxa numeric(14,2) NOT NULL,
            valor_liquido numeric(14,2) NOT NULL,
            data_pagamento date NOT NULL,
            situacao text NOT NULL
        ) ON COMMIT DROP
        """;

    public const string CopiarParcelas = """
        COPY parcelas_importadas (linha, nsu, autorizacao, data_hora_venda, bandeira, modalidade, parcela, total_parcelas,
                                  final_cartao, valor_bruto, taxa, valor_liquido, data_pagamento, situacao)
        FROM STDIN (FORMAT BINARY)
        """;

    /// <summary>(nsu, parcela) repetido: aponta a 2ª ocorrência e cita a linha da 1ª.</summary>
    public const string ParcelaRepetida = """
        INSERT INTO erros_do_conjunto (linha, coluna, mensagem)
        SELECT x.linha,
               'parcela',
               'A parcela ' || x.parcela || ' do NSU ' || x.nsu || ' já aparece na linha ' || p.primeira
                   || ': cada parcela deve aparecer uma vez no arquivo.'
        FROM parcelas_importadas x
        JOIN (SELECT nsu, parcela, min(linha) AS primeira FROM parcelas_importadas GROUP BY nsu, parcela) p
            ON p.nsu = x.nsu AND p.parcela = x.parcela
        WHERE x.linha > p.primeira
        """;

    /// <summary>
    /// NSU sem todas as parcelas de 1 a <c>total_parcelas</c>. Usa o total da primeira linha do NSU (as outras linhas
    /// que discordam dele já caem na regra seguinte) e aponta a primeira linha, na coluna <c>parcela</c>.
    /// </summary>
    public const string ParcelasFaltando = """
        INSERT INTO erros_do_conjunto (linha, coluna, mensagem)
        WITH primeiras AS (
            SELECT DISTINCT ON (nsu) nsu, linha, total_parcelas
            FROM parcelas_importadas
            ORDER BY nsu, linha
        )
        SELECT p.linha,
               'parcela',
               'O NSU ' || p.nsu || ' deve ter as parcelas de 1 a ' || p.total_parcelas
                   || ', mas faltam: ' || string_agg(g::text, ', ' ORDER BY g) || '.'
        FROM primeiras p
        CROSS JOIN LATERAL generate_series(1, p.total_parcelas) AS g
        WHERE NOT EXISTS (SELECT 1 FROM parcelas_importadas x WHERE x.nsu = p.nsu AND x.parcela = g)
        GROUP BY p.linha, p.nsu, p.total_parcelas
        """;

    /// <summary>Compara cada linha com a primeira do mesmo NSU, coluna a coluna, e aponta a que discorda.</summary>
    public const string ParcelasQueDiscordam = """
        INSERT INTO erros_do_conjunto (linha, coluna, mensagem)
        WITH primeiras AS (
            SELECT DISTINCT ON (nsu) *
            FROM parcelas_importadas
            ORDER BY nsu, linha
        )
        SELECT x.linha,
               c.coluna,
               'O valor de ' || c.coluna || ' (' || c.atual || ') é diferente do da linha ' || p.linha
                   || ' (' || c.primeiro || '): as parcelas de um mesmo NSU devem concordar.'
        FROM parcelas_importadas x
        JOIN primeiras p ON p.nsu = x.nsu AND p.linha < x.linha
        CROSS JOIN LATERAL (VALUES
            ('autorizacao', x.autorizacao::text, p.autorizacao::text),
            ('data_hora_venda',
                to_char(x.data_hora_venda, 'YYYY-MM-DD"T"HH24:MI:SS'),
                to_char(p.data_hora_venda, 'YYYY-MM-DD"T"HH24:MI:SS')),
            ('bandeira', x.bandeira, p.bandeira),
            ('modalidade', x.modalidade, p.modalidade),
            ('total_parcelas', x.total_parcelas::text, p.total_parcelas::text),
            ('final_cartao', x.final_cartao::text, p.final_cartao::text)
        ) AS c(coluna, atual, primeiro)
        WHERE c.atual IS DISTINCT FROM c.primeiro
        """;

    /// <summary>Igual ao das vendas, com a chave (nsu, parcela). Ver <see cref="GravarVendas"/>.</summary>
    public static readonly SqlDeGravacao GravarParcelas = new(
        ChaveDaTravaDeParcelas,
        Contar: """
            SELECT count(*) AS lidas,
                   count(*) FILTER (WHERE p.nsu IS NULL) AS novas,
                   count(*) FILTER (WHERE p.importacao_id < @importacao_id
                       AND (p.autorizacao, p.data_hora_venda, p.bandeira, p.modalidade, p.total_parcelas, p.final_cartao,
                            p.valor_bruto, p.taxa, p.valor_liquido, p.data_pagamento, p.situacao)
                           IS DISTINCT FROM
                           (t.autorizacao, t.data_hora_venda, t.bandeira, t.modalidade, t.total_parcelas, t.final_cartao,
                            t.valor_bruto, t.taxa, t.valor_liquido, t.data_pagamento, t.situacao)) AS atualizadas
            FROM parcelas_importadas t
            LEFT JOIN parcelas p ON p.nsu = t.nsu AND p.parcela = t.parcela
            """,
        Atualizar: """
            UPDATE parcelas p SET
                autorizacao = t.autorizacao,
                data_hora_venda = t.data_hora_venda,
                bandeira = t.bandeira,
                modalidade = t.modalidade,
                total_parcelas = t.total_parcelas,
                final_cartao = t.final_cartao,
                valor_bruto = t.valor_bruto,
                taxa = t.taxa,
                valor_liquido = t.valor_liquido,
                data_pagamento = t.data_pagamento,
                situacao = t.situacao,
                importacao_id = @importacao_id
            FROM parcelas_importadas t
            WHERE p.nsu = t.nsu AND p.parcela = t.parcela AND p.importacao_id < @importacao_id
            """,
        Inserir: """
            INSERT INTO parcelas (nsu, parcela, autorizacao, data_hora_venda, bandeira, modalidade, total_parcelas,
                                  final_cartao, valor_bruto, taxa, valor_liquido, data_pagamento, situacao, importacao_id)
            SELECT t.nsu, t.parcela, t.autorizacao, t.data_hora_venda, t.bandeira, t.modalidade, t.total_parcelas,
                   t.final_cartao, t.valor_bruto, t.taxa, t.valor_liquido, t.data_pagamento, t.situacao, @importacao_id
            FROM parcelas_importadas t
            WHERE NOT EXISTS (SELECT 1 FROM parcelas p WHERE p.nsu = t.nsu AND p.parcela = t.parcela)
            ORDER BY t.nsu, t.parcela
            """);
}

# Formatos dos arquivos

O Conciliador lê dois arquivos CSV, ambos fictícios (não copiam o layout de nenhuma adquirente real). Os exemplos estão em [`exemplos/`](../exemplos), com o gabarito das divergências que eles devem produzir. A leitura está no `Dominio` (`LeitorDeVendas` e `LeitorDeRecebiveis`), e o desenho está na [spec](specs/2026-12-04-c2-conciliador-design.md) (§4.2).

## Regras comuns
- **Codificação:** UTF-8, com ou sem BOM. No Excel, use **Salvar como → "CSV UTF-8 (delimitado por vírgulas)"**. O "CSV (separado por vírgulas)" comum salva em Windows-1252, e o arquivo é recusado com a mensagem `O arquivo não está em UTF-8. No Excel, salve como "CSV UTF-8".` (o leitor não troca as letras por `�` em silêncio).
- **Cabeçalho:** obrigatório, com os nomes e a ordem do layout (maiúsculas e minúsculas contam).
- **Separador:** `;` nas vendas e `,` no extrato. Se o arquivo usa o outro, o erro é um só, no cabeçalho: `O separador deste arquivo é a vírgula, mas o arquivo de vendas usa ponto e vírgula (;). Salve o arquivo com ; entre as colunas.`
- **Aspas:** um campo pode vir entre aspas, e é obrigatório quando tem o separador, aspas ou quebra de linha (`"V;1"`, `"1.250,00"`, aspas dobradas dentro do campo: `"V-""2"""`). Aspas no meio de um campo (`V-"12`), texto depois do fechamento (`"V-12"x`) ou aspas nunca fechadas dão `Aspas mal colocadas ou não fechadas.` naquela linha.
- **Espaços** em volta de cada campo são ignorados.
- **Linhas em branco** (ou só com espaços) são ignoradas, mas contam na numeração.
- **Número da linha:** o do editor de texto. O cabeçalho é a linha 1. Um campo entre aspas com quebra de linha ocupa várias linhas, e o erro aponta a linha onde o registro começa.
- **Um campo não passa de 1.000 caracteres.** É a proteção contra um arquivo sem quebra de linha. Passando disso, a leitura para com `A partir desta linha, há um campo com mais de 1.000 caracteres. Confira as aspas …`. A linha do erro é a primeira depois do último registro lido (onde o campo começou, por exemplo onde as aspas abriram e nunca fecharam), e não a linha onde o limite estourou; se houver linhas em branco antes, é a primeira delas.
- **Linha com o número errado de colunas:** um erro da linha inteira (`Coluna` vazia), e as colunas não são validadas.
- **Os erros:** cada erro tem a linha, a coluna e a mensagem. A leitura não para num erro de linha: todos os erros de cada linha são reportados. Só param a leitura o arquivo vazio, o cabeçalho errado (`Cabeçalho inválido. Esperado: …`, o que também acontece quando se envia o arquivo trocado), o arquivo que não é UTF-8 e o campo gigante.

## Vendas da loja (`;`, vírgula decimal)
```
id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao
V-000123;03/11/2026 09:15;1.250,00;credito;VISA;3;004512;concluida
V-000124;03/11/2026 09:20;12,50;pix;;1;;concluida
```
| Coluna | Regra | Exemplo de mensagem |
|---|---|---|
| `id_venda` | Texto de 1 a 40 caracteres | `Use um texto de 1 a 40 caracteres, como V-000123.` |
| `data_hora` | `dd/MM/aaaa HH:mm`, uma data que existe | `Use o formato dd/MM/aaaa HH:mm, como 03/11/2026 09:15.` |
| `valor` | De 0,01 a 999.999,99, vírgula e duas casas; o ponto de milhar é opcional e precisa estar bem colocado (`1.250,00` e `1250,00`, mas não `1.25,00`, `12,5`, `12.50` nem `R$ 5,00`) | `Use o valor com vírgula e duas casas, como 1.250,00 ou 12,50 (o ponto de milhar é opcional).` |
| `forma` | `credito`, `debito`, `pix` ou `dinheiro`, em minúsculas | `Use um destes valores, escrito assim: credito, debito, pix ou dinheiro.` |
| `bandeira` | `VISA`, `MASTERCARD`, `ELO`, `AMEX` ou `HIPERCARD`, em maiúsculas. Obrigatória no cartão; vazia em `pix` e `dinheiro` | `A bandeira é obrigatória no cartão. Use VISA, MASTERCARD, ELO, AMEX ou HIPERCARD.` |
| `parcelas` | De 1 a 12; sempre 1 fora do crédito | `Fora do crédito, as parcelas devem ser 1.` |
| `nsu` | Opcional; de 1 a 12 dígitos, lido como número (`004512` = 4512) | `Use só dígitos, de 1 a 12, como 004512.` |
| `situacao` | `concluida` ou `cancelada` | `Use um destes valores, escrito assim: concluida ou cancelada.` |

Com a `forma` inválida, a `bandeira` e as `parcelas` só são conferidas no que não depende da forma.

## Extrato de recebíveis da adquirente (`,`, centavos inteiros, datas ISO)
```
nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao
004512,A1B2C3,2026-11-03T09:15:42,VISA,CREDITO,1,3,4242,41668,1250,40418,2026-12-03,PAGA
```
Uma linha por parcela.

| Coluna | Regra | Exemplo de mensagem |
|---|---|---|
| `nsu` | De 1 a 12 dígitos, lido como número | `Use só dígitos, de 1 a 12, como 004512.` |
| `autorizacao` | 6 letras ou dígitos, sem acentos | `Use 6 letras ou dígitos, sem acentos nem símbolos, como A1B2C3.` |
| `data_hora_venda` | `aaaa-MM-ddTHH:mm:ss` | `Use o formato aaaa-MM-ddTHH:mm:ss, como 2026-11-03T09:15:42.` |
| `bandeira` | As mesmas cinco, em maiúsculas | `Use um destes valores, escrito assim: VISA, …` |
| `modalidade` | `DEBITO` ou `CREDITO` | `Use um destes valores, escrito assim: DEBITO ou CREDITO.` |
| `parcela`, `total_parcelas` | 1 ≤ `parcela` ≤ `total_parcelas` ≤ 12; `DEBITO` só com `total_parcelas` 1 | `A parcela (4) não pode passar do total de parcelas (3).` |
| `final_cartao` | 4 dígitos, lidos como texto (`0042` é um identificador) | `Use os 4 últimos dígitos do cartão, como 4242 (ou 0042, com o zero).` |
| `valor_bruto_centavos`, `taxa_centavos`, `valor_liquido_centavos` | Inteiros não negativos, até 12 dígitos. Viram reais (`41668` → 416,68) | `Use centavos inteiros, só com dígitos (até 12), como 41668 para R$ 416,68.` |
| `valor_liquido_centavos` (regra entre colunas) | `liquido = bruto − taxa` | `O líquido deve ser o bruto menos a taxa: esperado 40418 centavos (41668 − 1250), mas veio 40419.` |
| `data_pagamento` | `aaaa-MM-dd`: a data em que foi paga (`PAGA`) ou em que está prevista (`PREVISTA`) | `Use o formato aaaa-MM-dd, como 2026-12-03.` |
| `situacao` | `PAGA`, `PREVISTA` ou `ESTORNADA` | `Use um destes valores, escrito assim: PAGA, PREVISTA ou ESTORNADA.` |

## Regras de conjunto (conferidas na importação, a partir do 1.3)
O leitor só confere o que cabe numa linha. O que depende do arquivo inteiro fica para a importação (1.3), com a tabela temporária:
- o mesmo `id_venda`, ou o mesmo par (`nsu`, `parcela`), não se repete no arquivo;
- o extrato traz todas as parcelas de cada NSU (pagas e previstas), de 1 a `total_parcelas`;
- as parcelas de um NSU concordam em `autorizacao`, `data_hora_venda`, `bandeira`, `modalidade`, `total_parcelas` e `final_cartao`.

## Contrato de exemplo
É o contrato que o gabarito usa e que o 1.4 cria na subida. A taxa de uma parcela é `arredondar(bruto × taxa / 100, 2 casas, meio para cima)`, aceita com R$ 0,01 de diferença. O vencimento da parcela n é `data da venda + prazo + 30 × (n − 1)` dias, e passa para a segunda-feira se cair no fim de semana.

| Faixa | VISA, MASTERCARD | ELO, AMEX, HIPERCARD | Prazo |
|---|---|---|---|
| Débito | 1,49% | 1,99% | 1 dia |
| Crédito à vista | 2,99% | 3,49% | 30 dias |
| Parcelado de 2 a 6 | 3,49% | 3,99% | 30 dias |
| Parcelado de 7 a 12 | 3,99% | 4,49% | 30 dias |

## Arquivos de exemplo e gabarito
- `exemplos/vendas.csv`: 19 vendas de 03 a 06/11/2026, em UTF-8 **com** BOM (como o Excel salva o "CSV UTF-8") e com um campo entre aspas (`"1.250,00"`).
- `exemplos/recebiveis.csv`: 27 parcelas, em UTF-8 sem BOM, com NSU de 12 dígitos e zeros à esquerda. O extrato foi "tirado" em 10/12/2026: as parcelas com pagamento até essa data são `PAGA`, e as seguintes, `PREVISTA`.
- `exemplos/gabarito.csv` (`;`, UTF-8 com BOM, para abrir no Excel): `tipo;id_venda;nsus;explicacao`, uma linha por divergência esperada na conciliação de 01 a 30/11/2026. Os NSUs vão separados por espaço. O `id_venda` fica vazio quando a divergência é só de transação (`PagamentoSemVenda` e `PossivelCobrancaEmDobro`). O teste do 1.4 compara `tipo`, `id_venda` e `nsus`.
- Os horários da adquirente têm segundos e ficam a poucos segundos da venda da loja (a loja grava só os minutos). Os valores são todos diferentes entre os casos, salvo nos casos 5 e 15, onde o empate é o objetivo.

| # | Caso | `id_venda` | NSU | Valor | Divergência esperada |
|---|---|---|---|---|---|
| 1 | Crédito à vista VISA, casado pelo NSU (`100001` na loja, `000000100001` no extrato). Taxa 4,485 → 4,49 (meio para cima) | V-001 | 100001 | 150,00 | — |
| 2 | Parcelado 3x VISA (416,67 + 416,67 + 416,66), casado pelo NSU. A 2ª parcela vence num sábado (02/01/2027) e passa para a segunda (04/01). Na 2ª, a taxa cobrada é 14,55 contra 14,54 esperada (dentro da folga) | V-002 | 100002 | 1.250,00 | — |
| 3 | Débito MASTERCARD sem NSU na loja, casado pelos atributos (25 s de diferença) | V-003 | 100003 | 87,40 | — |
| 4 | Débito D+1 numa sexta (06/11), pago na segunda (09/11) | V-004 | 100004 | 64,90 | — |
| 5 | Dois cafés iguais (débito ELO, mesmo minuto, sem NSU, concluídos e pagos): casam em ordem | V-005A, V-005B | 100005, 200005 | 5,00 cada | — |
| 6 | Parcelado 7x MASTERCARD (7 × 100,00): a 1ª paga em 07/12, as outras previstas, de 30 em 30 dias | V-006 | 100006 | 700,00 | — |
| 7 | Venda no crédito AMEX com um NSU que o extrato não tem | V-007 | 100007 (só na loja) | 215,00 | `VendaSemPagamento` |
| 8 | Transação de débito HIPERCARD sem venda | — | 100008 (só no extrato) | 48,30 | `PagamentoSemVenda` |
| 9 | Casado pelo NSU, mas R$ 120,00 na loja e R$ 102,00 na adquirente (dígitos invertidos) | V-009 | 100009 | 120,00 / 102,00 | `DadosDiferentes` |
| 10 | Crédito à vista MASTERCARD cobrado a 3,49% (esperado 2,99%): taxa de 10,47 em vez de 8,97 | V-010 | 100010 | 300,00 | `TaxaDiferente` |
| 11 | Crédito à vista ELO, vencimento em 03/12 e pago em 08/12 | V-011 | 100011 | 410,00 | `ForaDoPrazo` (5 dias) |
| 12 | Uma venda e duas transações iguais (mesmo valor, bandeira e final do cartão 7777), com 2 min 45 s de diferença | V-012 | 100012 e 200012 | 89,90 | `PossivelCobrancaEmDobro` |
| 13 | Venda concluída, as duas parcelas estornadas | V-013 | 100013 | 330,00 (2 × 165,00) | `EstornoSemCancelamento` |
| 14 | Venda cancelada, transação paga | V-014 | 100014 | 156,00 | `CanceladaECobrada` |
| 15 | Duas vendas iguais no mesmo minuto, sem NSU, uma concluída e outra cancelada, e duas transações pagas | V-015A, V-015B | 100015, 200015 | 23,50 cada | `AConferir` (uma por venda, com os dois NSUs) |
| 16 | Vendas em `pix` (V-016A, 12,50) e `dinheiro` (V-016B, 20,00), uma venda cancelada sem transação (V-016C, 55,00) e uma transação estornada sem venda | V-016A, V-016B, V-016C | 100016 (só no extrato) | 66,60 | — |

Conferência das contas (taxa = bruto × % do contrato, meio para cima; vencimento = data da venda + prazo + 30 × (n − 1), ajustado ao fim de semana):

| NSU | Parcelas (bruto, em R$) | Taxa por parcela | Vencimento da 1ª parcela |
|---|---|---|---|
| 100001 | 150,00 | 4,49 (2,99%) | 03/12/2026 |
| 100002 | 416,67 · 416,67 · 416,66 | 14,54 · 14,55 · 14,54 (3,49%) | 03/12/2026 · 04/01/2027 · 01/02/2027 |
| 100003 | 87,40 | 1,30 (1,49%) | 04/11/2026 |
| 100004 | 64,90 | 0,97 (1,49%) | 09/11/2026 |
| 100005 e 200005 | 5,00 | 0,10 (1,99%) | 05/11/2026 |
| 100006 | 7 × 100,00 | 3,99 (3,99%) | 07/12/2026 e as outras em 04/01, 03/02, 05/03, 05/04, 04/05 e 03/06/2027 |
| 100008 | 48,30 | 0,96 (1,99%) | 06/11/2026 |
| 100009 | 102,00 | 3,05 (2,99%) | 04/12/2026 |
| 100010 | 300,00 | 10,47 cobrados (3,49%), 8,97 esperados (2,99%) | 04/12/2026 |
| 100011 | 410,00 | 14,31 (3,49%) | 03/12/2026 (pago em 08/12) |
| 100012 e 200012 | 89,90 | 2,69 (2,99%) | 07/12/2026 |
| 100013 | 165,00 · 165,00 | 6,58 (3,99%), estornadas | 04/12/2026 · 04/01/2027 |
| 100014 | 156,00 | 3,10 (1,99%) | 06/11/2026 |
| 100015 e 200015 | 23,50 | 0,35 (1,49%) | 09/11/2026 |
| 100016 | 66,60 | 2,32 (3,49%), estornada | 07/12/2026 |

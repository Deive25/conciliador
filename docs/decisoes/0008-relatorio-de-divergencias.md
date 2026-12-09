# 0008. Relatório de divergências: lista paginada e CSV por streaming

Status: aceita · Incremento 1.5, parte 1 · 2026-12-09

## Contexto
Depois da conciliação, quem usa precisa ler as divergências: numa tela, página a página, e no Excel brasileiro, que tem manias próprias (BOM, `;`, vírgula decimal). Uma conciliação tem no máximo dezenas de milhares de divergências, e o `id_venda` vem de um arquivo de fora, com texto livre.

## Decisão
- **Paginação por deslocamento** (`pagina` e `tamanho`, de 1 a 200), ordenada pelo `id`, que é a ordem do domínio. O `total` vem de um `COUNT(*)` com o mesmo filtro, que usa o índice (conciliação, tipo). Os parâmetros são lidos como texto e validados à mão, cada erro no seu campo, antes de procurar a conciliação.
- **A descrição em português é uma função pura do `Dominio`**, com um `NumberFormatInfo` próprio (vírgula decimal, ponto de milhar): o texto não depende da cultura da máquina nem do ICU da imagem Docker.
- **O CSV é feito para o Excel em português:** UTF-8 com BOM, `;`, `\r\n`, valor `1250,00` (sem milhar, para somar), data `dd/MM/yyyy`. Sem a linha `sep=;`, porque com ela o Excel ignora o BOM e estraga os acentos.
- **Proteção contra fórmulas** (OWASP) só nas colunas de texto (`id_venda` e `descricao`): o campo que começa com `=`, `+`, `-`, `@`, tabulação ou retorno de carro ganha um `'`. A coluna de valor fica de fora, para o `-1,50` continuar número.
- **Streaming:** a rota confere o `tipo` e a conciliação antes do primeiro byte (depois dele o código não muda mais) e lê com `AsNoTracking().AsAsyncEnumerable()`, escrevendo num `StreamWriter` sobre o corpo. A memória não cresce com o tamanho do relatório.

## Alternativas consideradas
- **Paginação por chave (*keyset*):** não deixa pular para a página 5, e o volume não pede.
- **CsvHelper com a proteção dele:** o modo de injeção do CsvHelper também mexe nos números negativos (`-1,50` viraria texto). O escritor próprio tem cerca de 20 linhas e é testado.
- **Montar o relatório na memória:** mais simples, mas o uso de memória acompanharia o relatório.
- **409 para a conciliação que não terminou:** a spec fixa os códigos. As divergências são gravadas na mesma transação que conclui o trabalho, então nunca existe metade, e a lista fica vazia.

## Consequências
- Uma falha no meio do CSV corta o download e fica no log, porque o código 200 já saiu.
- O deslocamento fica mais lento nas páginas muito fundas, o que não acontece com dezenas de milhares de linhas.
- **Pior:** o Excel mostra o `'` no começo de um `id_venda` suspeito (conferido: `'=1+1` aparece como texto). É o preço da proteção.

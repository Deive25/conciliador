# 0003. Leitura dos arquivos

Status: aceita · Incremento 1.2 · 2026-12-05

## Contexto
O sistema lê dois CSV (vendas da loja e extrato da adquirente) que podem ter milhões de linhas, com campos entre aspas, arquivos salvos pelo Excel e erros de digitação. A leitura precisa de memória constante, de cada erro com linha, coluna e mensagem em português, e de não parar no primeiro erro. O ADR 0001 dizia que o `Dominio` não depende de nada.

## Decisão
- **CsvHelper só no *parser*** (`CsvParser`, que devolve os campos como texto): ele resolve aspas, separador dentro de aspas e `\r\n`/`\n`. A validação de cada campo é código nosso (`Campos`, `LeitorDeVendas`, `LeitorDeRecebiveis`), com as mensagens em português.
- **O `Dominio` passa a ter uma dependência: o CsvHelper** (versão 33.1.0). É uma biblioteca de leitura de texto, sem acesso a arquivo, rede ou banco, então a regra do ADR 0001 vale no que importa: o `Dominio` continua testável sem Docker e sem infraestrutura.
- **Leitura por `IAsyncEnumerable<LinhaLida<T>>` a partir de um `Stream`:** quem consome puxa uma linha por vez (`await foreach`), e a memória não depende do tamanho do arquivo. O 1.3 grava com o `COPY` assíncrono do Npgsql, então a leitura também é assíncrona.
- **UTF-8 estrito**, com ou sem BOM: um byte inválido (arquivo do Excel em "CSV" comum, que é Windows-1252) para a leitura com a instrução de salvar como "CSV UTF-8", em vez de trocar as letras por `�`.
- **Erro de linha não para a leitura** (o 1.3 guarda os 100 primeiros erros e o total). Só param a leitura o cabeçalho errado, o arquivo que não é UTF-8 e o campo com mais de 1.000 caracteres.

## Alternativas consideradas
- **`GetRecords<T>` com `ClassMap` e conversores do CsvHelper:** é menos código, mas as mensagens saem em inglês, o primeiro erro de conversão lança exceção e interrompe a leitura, e cada regra fica escondida num conversor.
- **Um `Split(';')` próprio:** não dá conta de aspas, de `;` dentro de aspas nem de quebra de linha dentro de um campo.
- **A leitura no `Processamento`:** o `Dominio` ficaria sem dependência, mas a leitura não seria testável sem o projeto do banco, e as regras de campo são regras do domínio.
- **CsvHelper 34.x (a última):** é uma reescrita com outra API (leitura por bytes, sem `CsvParser`, e o limite de tamanho é do registro, e não do campo). Os testes que cobrem a leitura são independentes do CsvHelper, então a troca é possível, mas exige reescrever o `LeitorCsv`.

## Consequências
- Cada regra de campo é um método pequeno, com teste próprio, e a leitura se testa com um `MemoryStream` ou com um fluxo sem fim, sem Docker.
- **Pior:** o `Dominio` agora depende de uma biblioteca de terceiros, e a atualização do CsvHelper para a 34 não é só trocar a versão.
- **Pior:** o `CsvParser` não aceita cancelamento no meio de uma leitura bloqueada: o leitor confere o cancelamento a cada linha.
- **Pior:** com aspas abertas e nunca fechadas, o CsvHelper junta o resto do arquivo num campo só. O leitor dá o erro de campo gigante na linha onde o registro começou (a primeira depois do último registro lido), e não onde o limite estourou. Como o resto do arquivo vira um campo só, nada mais é lido depois (se esse campo passar de 1.000 caracteres, a leitura para com o erro do campo gigante).

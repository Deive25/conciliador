# 0004. Envio dos arquivos e idempotência

Status: aceita · Incremento 1.3, parte 1 · 2026-12-07

## Contexto
Os arquivos podem ter centenas de MB e chegam por HTTP. A API precisa guardá-los sem encher a memória, reconhecer o mesmo arquivo enviado duas vezes (inclusive ao mesmo tempo) e nunca deixar um trabalho na fila sem o arquivo que ele vai ler.

## Decisão
- **O *multipart* é lido sem buffer.** A rota usa o `MultipartReader` e copia a seção `arquivo` direto para a pasta de entrada, bloco a bloco. Cada bloco passa por um `IncrementalHash` (SHA-256), então gravar e calcular o hash saem da mesma leitura, com memória constante. O limite (`Importacao:TamanhoMaximoEmBytes`) é contado durante a cópia: ao passar dele, o arquivo parcial é apagado e a resposta é 413.
- **Idempotência por índice único parcial:** `importacoes (tipo, sha256) WHERE NOT falhou`. O envio confere antes (o caso comum, sem exceção). Se o `INSERT` bater no índice, que é o caso de dois envios simultâneos (`23505`, conferido pelo nome do índice), o envio apaga o seu arquivo e devolve a importação vencedora com 200. A coluna `falhou` existe porque um índice parcial só enxerga a própria tabela; ela muda junto com a situação do trabalho. Uma importação que falhou não bloqueia o reenvio.
- **Nunca há trabalho sem arquivo:** o arquivo é gravado inteiro antes do `INSERT`, e o trabalho e a importação entram numa transação só. Qualquer saída que não crie a importação apaga o arquivo. Na pasta, o nome é `{guid}.csv`; o nome do cliente é guardado só como informação, limpo e com até 255 caracteres, e nunca vira caminho.
- **Erro de quem enviou ou do servidor:** uma falha ao ler o corpo (envio cortado no meio, *multipart* malformado) responde 400 em `errors.arquivo`; uma falha ao gravar na pasta continua 500. Só as leituras do corpo viram `EnvioInterrompidoException`, porque o 413 do Kestrel (`BadHttpRequestException`) também é uma `IOException`.

## Alternativas consideradas
- **`IFormFile`:** é mais simples, mas acima de 64 KB o ASP.NET grava um temporário antes de entregar o arquivo, e a cópia para a pasta seria uma segunda gravação.
- **Chave de idempotência enviada pelo cliente:** obriga todo cliente a gerar a chave, e um arquivo igual enviado por outra pessoa passaria como novo. O hash do conteúdo dispensa o cliente.
- **Trava em memória (um `lock` ou semáforo por hash):** não vale com duas instâncias da API e some quando o processo reinicia. O índice vale para qualquer número de instâncias.
- **Índice único sem filtro:** um arquivo que falhou nunca mais poderia ser reenviado, e a spec pede o contrário (§4.3).

## Consequências
- O envio de um arquivo repetido ainda grava e calcula o hash do arquivo todo antes de descobrir que ele já existe (e depois apaga a cópia). É o preço de não confiar em um hash enviado pelo cliente.
- Um envio que o cliente interrompe, ou uma queda da API no meio, pode deixar um arquivo órfão na pasta. Como nenhum trabalho aponta para ele, não faz mal; a limpeza de órfãos fica fora do 1.3.
- A pasta de entrada precisa ser a mesma para a API e para o Worker (no Compose, um volume nomeado).

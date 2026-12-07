# Conciliador de Pagamentos

O pequeno comércio vende no cartão e recebe da adquirente (a empresa da maquininha) o dinheiro das vendas, já descontada a taxa e em parcelas. Quase ninguém confere se o que foi pago bate com o que foi vendido: uma venda nunca paga, uma taxa acima do contrato, uma cobrança em dobro ou um estorno não registrado passam despercebidos.

O Conciliador recebe o CSV de vendas da loja e o extrato de recebíveis da adquirente, casa as vendas com as transações, confere a taxa e o prazo do contrato e aponta cada divergência num relatório. O desenho completo está em [`docs/specs/2026-12-04-c2-conciliador-design.md`](docs/specs/2026-12-04-c2-conciliador-design.md).

## Estado
Projeto em construção, por incrementos (a lista está na §9 da spec).

- **1.1 Esqueleto (concluído, PR #1 com o CI verde):** solução .NET 10, a regra do vencimento da parcela, o banco com a migração inicial, `/saude`, erros em ProblemDetails, OpenAPI com Scalar, o Worker que espera o banco, Docker Compose e CI.
- **1.2 Leitura dos arquivos (concluído, PR #2 com o CI verde):** o `Dominio` lê as vendas da loja e o extrato da adquirente por *streaming*, com os erros por linha e coluna em português. Os formatos estão em [`docs/formatos.md`](docs/formatos.md), e os arquivos de exemplo, com o gabarito das divergências, em [`exemplos/`](exemplos).
- **1.3 Importação idempotente e fila, parte 1 (envio e consultas; revisão independente aprovada, falta o PR):** `POST /importacoes` grava o arquivo na pasta de entrada sem guardá-lo na memória, calcula o SHA-256 na mesma leitura e devolve a importação que já existe quando o mesmo arquivo chega de novo, também em envios simultâneos. `GET /importacoes` e `GET /importacoes/{id}` mostram a situação. A parte 2 (a fila e o processador) vem em seguida.
- Ainda não existem: o processamento do arquivo, o casamento e o relatório.

## Como rodar
Precisa do Docker.

```bash
cp .env.example .env
# edite o .env e defina POSTGRES_PASSWORD
docker compose up --build
```

- Saúde da API: <http://localhost:5090/saude> (200 `Healthy`; 503 `Unhealthy` se o banco cair).
- Documentação interativa: <http://localhost:5090/scalar> (o OpenAPI está em `/openapi/v1.json`).
- O Worker avisa no log que está pronto: `docker compose logs worker` mostra "Processador pronto.".
- O banco fica na porta 5434 do computador.
- Os arquivos enviados ficam num volume (`entrada`, montado em `/dados/entrada` na API e no Worker).
- Enviar um arquivo (os de exemplo estão em `exemplos/`; o `tipo` é `vendas` ou `recebiveis`):
  ```bash
  curl -i -F "arquivo=@exemplos/vendas.csv" "http://localhost:5090/importacoes?tipo=vendas"
  ```
  Responde 202 com `Location: /importacoes/{id}` na primeira vez e 200 com a mesma importação se o mesmo arquivo for enviado de novo. `curl http://localhost:5090/importacoes` lista as 50 mais recentes.
- Sem o `.env` (ou sem a senha), o Compose para com "Defina POSTGRES_PASSWORD no .env".
- Para apagar tudo, inclusive os dados: `docker compose down -v`.

## Como testar
```bash
dotnet test
```
Os testes de integração sobem um PostgreSQL 17 num container (Testcontainers), então o Docker precisa estar aberto. Os testes de unidade (`tests/Conciliador.Testes.Unidade`) não usam Docker.

## Arquitetura
```mermaid
flowchart LR
    loja[CSV de vendas da loja] --> api
    adq[Extrato da adquirente] --> api
    api[API<br/>Minimal APIs] -->|arquivo| pasta[(Pasta de entrada)]
    api -->|trabalho na fila| banco[(PostgreSQL<br/>fila + dados)]
    worker[Worker<br/>processador] -->|SKIP LOCKED| banco
    worker -->|lê por streaming| pasta
    api -->|resumo, divergências, CSV| pessoa[Quem confere]
```
A API recebe os arquivos, grava cada um na pasta de entrada e cria o trabalho numa tabela do PostgreSQL, que faz o papel de fila. O Worker pega os trabalhos com `FOR UPDATE SKIP LOCKED`, lê o arquivo por *streaming* e grava tudo numa transação só. No deploy gratuito, o mesmo processador roda dentro da API (`Processamento:NaApi=true`). **Hoje existem a API (com o envio e a consulta das importações, 1.3), o Worker que espera o banco, o banco e, no `Dominio`, a leitura dos dois arquivos (1.2)**; o Worker ainda não consome a fila (parte 2 do 1.3), e o casamento vem depois.

## Estrutura
- `src/Conciliador.Dominio`: regras puras, só com o CsvHelper como dependência (o vencimento da parcela e a leitura dos dois arquivos).
- `src/Conciliador.Processamento`: EF Core, migrações, o recebimento dos arquivos (`Importacoes/`) e o processador de trabalhos, compartilhados pela API e pelo Worker.
- `src/Conciliador.Api`: Minimal APIs (`/saude` e `/importacoes`), ProblemDetails e a documentação.
- `src/Conciliador.Worker`: um *host* que só roda o processador.

## Decisões
- [0001. Estrutura da solução](docs/decisoes/0001-estrutura-da-solucao.md)
- [0002. Migrações na API e Worker que espera](docs/decisoes/0002-migracoes-na-api-e-worker-que-espera.md)
- [0003. Leitura dos arquivos](docs/decisoes/0003-leitura-dos-arquivos.md)
- [0004. Envio dos arquivos e idempotência](docs/decisoes/0004-envio-e-idempotencia.md)

## Roteiro de entrevista
- **Por que um projeto `Processamento` separado da API?** Porque o mesmo código roda em dois lugares: no Worker, no Compose, e dentro da API, no deploy gratuito, onde um *Background Worker* seria pago. A chave `Processamento:NaApi` escolhe; ela vem desligada, para a API nunca processar por acidente.
- **Quem aplica as migrações?** Só a API, na subida. O Worker nunca migra: ele tenta a cada 2 s até o banco responder e não haver migração pendente, e só então registra "Processador pronto.". Isso dispensa um *healthcheck* HTTP no Compose (a imagem da API não tem `curl`) e vale em qualquer ambiente.
- **E se o banco recusar a conexão?** O Worker não cai e registra o motivo real uma vez (por exemplo, "senha incorreta"), em vez de repetir o erro a cada tentativa. Esse ajuste saiu da revisão independente: antes, uma senha errada aparecia só como "Aguardando o banco…".
- **Por que Minimal APIs, se o projeto anterior usa controllers?** Para mostrar os dois estilos; aqui as rotas são poucas, e o .NET 10 já traz a validação nativa para elas.
- **Como os erros de configuração aparecem?** Sem a connection string, a subida falha com o nome da variável a configurar; sem a senha no `.env`, o Compose nem sobe. Os dois casos têm teste ou verificação.
- **Como o leitor de CSV não carrega o arquivo na memória?** Ele devolve um `IAsyncEnumerable` a partir de um `Stream`: quem consome puxa uma linha por vez. Um teste prova isso com um fluxo sem fim, que devolve a primeira linha em vez de travar.
- **Por que o CsvHelper só separa os campos, e a validação é código próprio?** Com os conversores do CsvHelper, as mensagens saem em inglês e o primeiro erro interrompe a leitura. Assim, cada regra é um método pequeno, testável, e o leitor reporta todos os erros de cada linha, com linha e coluna.
- **O que acontece com um CSV salvo pelo Excel em Windows-1252?** O leitor lê em UTF-8 estrito e para com "O arquivo não está em UTF-8. No Excel, salve como CSV UTF-8", em vez de trocar o `ç` por `�` sem avisar.
- **E um arquivo sem quebra de linha, ou com aspas que nunca fecham?** Nenhum campo passa de 1.000 caracteres, então o leitor para cedo, sem ler o resto. A revisão independente achou que, com aspas abertas, o erro apontava a linha onde o limite estourou, longe da causa. Agora ele aponta a linha onde o registro começou.
- **Por que o CsvHelper 33, e não o 34?** O 34 é uma reescrita voltada a desempenho, sem o `CsvParser` em que a leitura se apoia. Fixar a 33.1.0 manteve o desenho aprovado; migrar mexe só na classe comum de leitura (ADR 0003).
- **Como saber se os exemplos estão certos antes de existir o casamento?** Cada caso tem a divergência esperada no `exemplos/gabarito.csv`. A revisão independente recalculou à mão as taxas, os vencimentos e o casamento de todos os casos. O teste automático do gabarito entra no 1.4.
- **Como o envio evita guardar o arquivo na memória?** A rota lê o corpo com o `MultipartReader` e copia a seção `arquivo` direto para a pasta, bloco a bloco, passando cada bloco por um SHA-256 incremental. Sem `IFormFile`: acima de 64 KB ele grava um temporário, e a cópia seria uma segunda gravação.
- **E se o mesmo arquivo chegar duas vezes ao mesmo tempo?** Um índice único parcial (`tipo`, `sha256`, só as importações que não falharam) deixa passar um só. Quem perde a corrida apaga a própria cópia e devolve a importação vencedora com 200. Uma trava em memória não valeria com duas instâncias da API.
- **Por que o arquivo é gravado antes do `INSERT`?** Para nunca existir um trabalho na fila sem o arquivo. Se o `INSERT` falha, o arquivo é apagado; o pior caso é um arquivo órfão, que não faz mal.
- **Um envio cortado no meio é erro de quem?** De quem enviou: responde 400, e o arquivo parcial é apagado. Já uma falha ao gravar na pasta é do servidor e continua 500. A revisão independente achou o envio cortado dando 500. A correção converte só as falhas de leitura do corpo, e não toda `IOException`, porque o 413 do Kestrel também é uma `IOException` e precisa continuar 413.

## Próximos passos
- **1.3, parte 2:** a fila e o processador (trabalhos com `SKIP LOCKED`, `COPY`, as regras de conjunto dos arquivos e "a mais nova vence").
- Depois, o casamento e as divergências (1.4), conforme a §9 da spec.

## Como foi feito
Desenvolvido com apoio de ferramentas de IA, com as decisões e a revisão feitas por mim.

Cada incremento segue o mesmo caminho: spec, plano, desenvolvimento com teste primeiro, revisão independente e conferência real (testes contra o banco e o Compose no ar) antes de entrar na `main`.

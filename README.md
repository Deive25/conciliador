# Conciliador de Pagamentos

O pequeno comércio vende no cartão e recebe da adquirente (a empresa da maquininha) o dinheiro das vendas, já descontada a taxa e em parcelas. Quase ninguém confere se o que foi pago bate com o que foi vendido: uma venda nunca paga, uma taxa acima do contrato, uma cobrança em dobro ou um estorno não registrado passam despercebidos.

O Conciliador recebe o CSV de vendas da loja e o extrato de recebíveis da adquirente, casa as vendas com as transações, confere a taxa e o prazo do contrato e aponta cada divergência num relatório. O desenho completo está em [`docs/specs/2026-12-04-c2-conciliador-design.md`](docs/specs/2026-12-04-c2-conciliador-design.md).

## Estado
Projeto em construção, por incrementos (a lista está na §9 da spec).

- **1.1 Esqueleto (concluído, PR #1 com o CI verde):** solução .NET 10, a regra do vencimento da parcela, o banco com a migração inicial, `/saude`, erros em ProblemDetails, OpenAPI com Scalar, o Worker que espera o banco, Docker Compose e CI.
- **1.2 Leitura dos arquivos (concluído, PR #2 com o CI verde):** o `Dominio` lê as vendas da loja e o extrato da adquirente por *streaming*, com os erros por linha e coluna em português. Os formatos estão em [`docs/formatos.md`](docs/formatos.md), e os arquivos de exemplo, com o gabarito das divergências, em [`exemplos/`](exemplos).
- **1.3 Importação idempotente e fila (concluído em duas partes, PRs #3 e #4 com o CI verde):**
  - **Envio e consultas:** `POST /importacoes` grava o arquivo na pasta de entrada sem guardá-lo na memória, calcula o SHA-256 na mesma leitura e devolve a importação que já existe quando o mesmo arquivo chega de novo, também em envios simultâneos. `GET /importacoes` e `GET /importacoes/{id}` mostram a situação.
  - **Fila e processador:** o Worker (ou a API, com `Processamento:NaApi=true`) pega cada trabalho com `FOR UPDATE SKIP LOCKED`, lê o arquivo por *streaming*, grava por `COPY` numa tabela temporária, confere as regras de conjunto em SQL e grava em `vendas` e `parcelas` com `ON CONFLICT`, numa transação só. Um arquivo com erro não grava nada, a importação mais nova vence em qualquer ordem de processamento, e uma falha no meio gera até 3 tentativas.
- **1.4 Contrato e casamento (concluído em duas partes; a parte 1 no PR #5, com o CI verde):**
  - **O núcleo no domínio (parte 1):** o `Dominio` casa as vendas com as transações em duas passadas: primeiro pelo NSU e, para o que sobrar, pelo valor, pela bandeira, pela faixa e pelas parcelas, a até 24 h. Ele confere a taxa e o prazo do contrato, aponta as 9 divergências e monta o resumo. Os exemplos dão exatamente o gabarito, e a mesma entrada em qualquer ordem dá o mesmo resultado.
  - **Contrato e conciliação na API (parte 2):** `GET/PUT /contrato`, com o contrato de exemplo criado na subida, e `POST /conciliacoes`, que vira um trabalho na fila. A conciliação espera as importações enviadas antes dela, lê os dados num retrato consistente do banco e grava as divergências e o resumo. Os exemplos dão exatamente o gabarito de ponta a ponta, pela API.
- **1.5 Relatório e página (em duas partes; a parte 1 no PR #7, com o CI verde):**
  - **O relatório na API (parte 1):** `GET /conciliacoes/{id}/divergencias` lista as divergências paginadas, com filtro por tipo e uma descrição em português de cada uma, e `GET /conciliacoes/{id}/divergencias.csv` as entrega num CSV que o Excel brasileiro abre com os acentos, por *streaming* e com proteção contra fórmulas. O `GET /importacoes/{id}` passou a descrever o corpo no OpenAPI.
  - **A página (parte 2):** em `/`, a própria API serve uma página única, sem framework e sem *build*. Ela envia os arquivos (ou os exemplos, com um botão), acompanha as importações, pede a conciliação de um período e mostra o resultado: o resumo, as divergências com filtro e paginação e o CSV. Conferida no navegador, no desktop e a 375 px.
- **1.6 Desempenho (concluído, aguardando o PR):** uma ferramenta gera arquivos em escala com o gabarito das divergências e mede as metas da spec, com o tempo de cada etapa no log. A importação de 1 milhão de parcelas caiu de 74,1 s para 47,4 s (pior de 3), e a conciliação de 100 mil vendas e 150 mil parcelas leva 2,9 s. Ver [Desempenho](#desempenho) e o [ADR 0010](docs/decisoes/0010-medicao-de-desempenho.md).

## Como rodar
Precisa do Docker.

```bash
cp .env.example .env
# edite o .env e defina POSTGRES_PASSWORD
docker compose up --build
```

- **A página:** <http://localhost:5090/>. O caminho mais curto: "Enviar os exemplos", esperar as duas importações ficarem "Concluído" e "Conciliar" (o período já vem com novembro de 2026, o dos exemplos). O resultado mostra as 10 divergências do gabarito, e "Baixar CSV" acompanha o filtro.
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
- Em poucos segundos o Worker processa o arquivo: `curl http://localhost:5090/importacoes/1` mostra a situação `concluido` e as contagens (19 vendas lidas no exemplo). Um arquivo com erro fica `falhou`, com os 100 primeiros erros (linha, coluna e mensagem) e o total, e nada é gravado.
- O contrato de taxa e prazo: na primeira subida, a API cria o de exemplo (as 5 bandeiras e as 4 faixas de [`docs/formatos.md`](docs/formatos.md)). `curl http://localhost:5090/contrato` mostra as condições. O `PUT` troca o contrato inteiro e aceita um contrato parcial:
  ```bash
  curl -i -X PUT http://localhost:5090/contrato -H "Content-Type: application/json" \
    -d '{"condicoes":[{"bandeira":"VISA","faixa":"CreditoAVista","taxa":2.99,"prazoDias":30}]}'
  ```
  A bandeira vai como nos arquivos (`VISA`, `MASTERCARD`, `ELO`, `AMEX`, `HIPERCARD`) e a faixa como `Debito`, `CreditoAVista`, `Parcelado2a6` ou `Parcelado7a12`. Um contrato inválido responde 400 com todos os erros por campo (por exemplo, `condicoes[0].taxa`), e o anterior fica intacto.
- Conciliar um período (no máximo 31 dias), depois de enviar os dois exemplos (`exemplos/recebiveis.csv` com `tipo=recebiveis`):
  ```bash
  curl -i -X POST http://localhost:5090/conciliacoes -H "Content-Type: application/json" \
    -d '{"de":"2026-11-01","ate":"2026-11-30"}'
  ```
  Responde 202 com `Location: /conciliacoes/{id}`. A conciliação espera as importações enviadas antes dela. Quando ela termina, `curl http://localhost:5090/conciliacoes/1` mostra a situação `concluido` e o resumo: com os exemplos, 17 vendas no cartão, 18 transações, 13 pares (10 pelo NSU e 3 pelos atributos) e as 10 divergências do `exemplos/gabarito.csv`, contadas por tipo. `curl http://localhost:5090/conciliacoes` lista as 50 mais recentes. As divergências, uma a uma, vêm pela lista paginada e pelo CSV (próximo item).
- As divergências de uma conciliação, na ordem do relatório, e o CSV para o Excel:
  ```bash
  curl "http://localhost:5090/conciliacoes/1/divergencias?tipo=TaxaDiferente&pagina=1&tamanho=50"
  curl -OJ "http://localhost:5090/conciliacoes/1/divergencias.csv"
  ```
  A lista responde `{ pagina, tamanho, total, totalDePaginas, itens }`, e cada item traz tipo, data, `idVenda`, `nsus`, `valor`, uma `descricao` em português e o `detalhe` estruturado. O `tipo` aceita só a grafia da spec (`TaxaDiferente`), a `pagina` começa em 1 e o `tamanho` vai de 1 a 200 (padrão 50). Um parâmetro inválido responde 400 no campo certo, e uma conciliação inexistente, 404. O CSV tem as colunas `tipo;data;id_venda;nsus;valor;descricao`, em UTF-8 com BOM, com o valor `1250,00` e a data `03/12/2026`, e também aceita o `tipo`. Uma conciliação que não terminou tem a lista vazia (e o CSV só com o cabeçalho).
- Configurações com padrão (no Compose, como variáveis de ambiente com `__`): `Importacao__TamanhoMaximoEmBytes` (200 MiB), `Importacao__TempoLimiteDoComando` (10 min por comando da importação) e `Processamento__IntervaloDeEspera` (2 s entre as consultas à fila vazia).
- Sem o `.env` (ou sem a senha), o Compose para com "Defina POSTGRES_PASSWORD no .env".
- Para apagar tudo, inclusive os dados: `docker compose down -v`.

## Como testar
```bash
dotnet test
```
Os testes de integração sobem um PostgreSQL 17 num container (Testcontainers), então o Docker precisa estar aberto. Os testes de unidade (`tests/Conciliador.Testes.Unidade`) não usam Docker. A página não tem teste de JS: os testes de integração conferem que ela e os exemplos saem com a CSP e o tipo certos e que o HTML e o JS não usam `innerHTML` nem estilo ou evento em linha, e o resto é conferido no navegador.

Os dois comandos de desempenho também precisam do Docker e rodam só em `Release` (em `Debug` a medição se recusa, porque os números não valeriam):
```bash
dotnet run -c Release --project ferramentas/Conciliador.Medicao -- gerar --pasta ./arquivos --vendas 100000 --parcelas 150000
dotnet run -c Release --project ferramentas/Conciliador.Medicao            # o mesmo que "medir"
```

## Desempenho
A medição (`medir`) gera os arquivos com uma semente fixa, sobe um PostgreSQL 17 novo por repetição, processa tudo dentro do processo (com o coletor de lixo de estação de trabalho, como o Worker) e confere a conciliação contra o gabarito da geração. A meta vale para o **pior de 3 repetições**. Máquina: Intel i5-10400F (12 núcleos lógicos), 16 GB, Windows 10, Docker Desktop, .NET 10 e PostgreSQL 17.12. Os números valem como comparação nesta máquina, não como promessa para outra.

| Medida | Meta | Antes (pior / mediana) | Depois (pior / mediana) |
|---|---|---|---|
| Importar 1.000.000 de parcelas | ≤ 60 s | 74,1 s / 72,8 s (reprovado) | **47,4 s / 46,1 s** |
| Pico de memória dessa importação | < 300 MB | 164,6 MB / 148,9 MB | 202,6 MB / 156,2 MB |
| Conciliar 100 mil vendas e 150 mil parcelas | ≤ 20 s | 3,6 s / 2,5 s | 2,9 s / 2,0 s |

O gabarito confere nas três repetições (3.772 divergências). O tempo por etapa da importação de 1 M, depois da otimização (pior / mediana): leitura e `COPY` 7,1 s / 5,2 s, regras de conjunto 10,8 s / 8,6 s e gravação 31,5 s / 31,4 s (antes: 61,3 s / 58,2 s). A conciliação gasta 1,3 s lendo o retrato, 0,7 s casando e 0,9 s gravando.

**O que foi otimizado e por quê.** O `EXPLAIN (ANALYZE, BUFFERS)` da gravação mostrou duas metades de 30 s: o gatilho da chave estrangeira, chamado uma vez por linha, e a sonda no índice do `INSERT … ON CONFLICT`. `ANALYZE`, `work_mem` e tirar o `RETURNING` ganhavam menos de 5 s juntos. A gravação passou a pegar uma trava consultiva por tipo e usar `UPDATE` mais `INSERT … WHERE NOT EXISTS`. A chave estrangeira ficou, e o preço é que duas importações do mesmo tipo gravam em fila (ADR 0010).

**Conferido também no Compose, com o Worker de verdade** (na revisão independente):
- a importação de 1 M levou 50,5 s pelo log do Worker, com pico de 83 MiB no `docker stats`;
- o CSV da conciliação baixado da API bate com o gabarito;
- com 200 mil divergências a mais (com `detalhe` em `jsonb`), quatro downloads simultâneos de até 80 MB deixaram a API entre 112 e 156 MiB: a memória não acompanha o tamanho do arquivo.

**Dois números sem meta, para saber:**
- reimportar o mesmo arquivo de 1 M leva cerca de 69 s, porque o `UPDATE` regrava as linhas para a importação mais nova ficar dona delas;
- a conciliação chega a cerca de 330 MB de pico, o que pesa no limite de memória do deploy gratuito (1.7).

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
A API recebe os arquivos, grava cada um na pasta de entrada e cria o trabalho numa tabela do PostgreSQL, que faz o papel de fila. O Worker pega os trabalhos com `FOR UPDATE SKIP LOCKED`, lê o arquivo por *streaming* e grava tudo numa transação só (cada tipo de arquivo grava sob uma trava consultiva, em fila, e a mais nova vence). A conciliação é outro trabalho da mesma fila: ela só é pega quando as importações anteriores terminaram, lê o período num retrato do banco, chama o casamento do `Dominio` e grava o resultado. No deploy gratuito, o mesmo processador roda dentro da API (`Processamento:NaApi=true`). **Hoje existem a API (importações, contrato, conciliações, o relatório das divergências e a página em `/`), o Worker que consome a fila, o banco e, no `Dominio`, a leitura dos dois arquivos, o contrato e o casamento.** A página é feita de arquivos estáticos que a API serve e só conversa com as rotas públicas dela.

## Estrutura
- `src/Conciliador.Dominio`: regras puras, só com o CsvHelper como dependência: o vencimento da parcela, a leitura dos dois arquivos, o contrato (`Contratos/`) e o casamento com as divergências e o resumo (`Conciliacoes/`).
- `src/Conciliador.Processamento`: EF Core, migrações, o recebimento e a importação dos arquivos (`Importacoes/`), o contrato gravado (`Contratos/`), a criação e a execução das conciliações (`Conciliacoes/`), a fila (`Fila/`) e o processador de trabalhos, compartilhados pela API e pelo Worker.
- `src/Conciliador.Api`: Minimal APIs (`/saude`, `/importacoes`, `/contrato` e `/conciliacoes`), ProblemDetails e a documentação.
- `src/Conciliador.Worker`: um *host* que só roda o processador.
- `ferramentas/Conciliador.Medicao`: o gerador de arquivos em escala com gabarito e a medição das metas de desempenho (`Gerador/`, `Medicao/`).

## Decisões
- [0001. Estrutura da solução](docs/decisoes/0001-estrutura-da-solucao.md)
- [0002. Migrações na API e Worker que espera](docs/decisoes/0002-migracoes-na-api-e-worker-que-espera.md)
- [0003. Leitura dos arquivos](docs/decisoes/0003-leitura-dos-arquivos.md)
- [0004. Envio dos arquivos e idempotência](docs/decisoes/0004-envio-e-idempotencia.md)
- [0005. Fila no PostgreSQL e importação com `COPY`](docs/decisoes/0005-fila-no-postgresql.md)
- [0006. Casamento em duas passadas no domínio](docs/decisoes/0006-casamento-em-duas-passadas.md)
- [0007. Conciliação na fila, com retrato e o esperado gravado](docs/decisoes/0007-conciliacao-na-fila.md)
- [0008. Relatório de divergências: lista paginada e CSV por streaming](docs/decisoes/0008-relatorio-de-divergencias.md)
- [0009. A página: arquivos estáticos, sem framework, com CSP e `textContent`](docs/decisoes/0009-pagina-estatica.md)
- [0010. Medição de desempenho e a gravação sem `ON CONFLICT`](docs/decisoes/0010-medicao-de-desempenho.md)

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
- **Como saber se os exemplos estão certos antes de existir o casamento?** Cada caso tem a divergência esperada no `exemplos/gabarito.csv`. A revisão independente recalculou à mão as taxas, os vencimentos e o casamento de todos os casos. Desde o 1.4, um teste roda o casamento sobre os exemplos e compara o resultado com o gabarito, sem nenhuma divergência a mais nem a menos.
- **Como o envio evita guardar o arquivo na memória?** A rota lê o corpo com o `MultipartReader` e copia a seção `arquivo` direto para a pasta, bloco a bloco, passando cada bloco por um SHA-256 incremental. Sem `IFormFile`: acima de 64 KB ele grava um temporário, e a cópia seria uma segunda gravação.
- **E se o mesmo arquivo chegar duas vezes ao mesmo tempo?** Um índice único parcial (`tipo`, `sha256`, só as importações que não falharam) deixa passar um só. Quem perde a corrida apaga a própria cópia e devolve a importação vencedora com 200. Uma trava em memória não valeria com duas instâncias da API.
- **Por que o arquivo é gravado antes do `INSERT`?** Para nunca existir um trabalho na fila sem o arquivo. Se o `INSERT` falha, o arquivo é apagado; o pior caso é um arquivo órfão, que não faz mal.
- **Um envio cortado no meio é erro de quem?** De quem enviou: responde 400, e o arquivo parcial é apagado. Já uma falha ao gravar na pasta é do servidor e continua 500. A revisão independente achou o envio cortado dando 500. A correção converte só as falhas de leitura do corpo, e não toda `IOException`, porque o 413 do Kestrel também é uma `IOException` e precisa continuar 413.
- **Como dois processadores nunca pegam o mesmo trabalho?** Cada trabalho roda numa transação que o pega com `FOR UPDATE SKIP LOCKED`: quem chega depois pula a linha travada e pega a próxima. Se o processo cai, o PostgreSQL solta a trava, e o trabalho volta como estava, sem a coluna "processando" e sem prazo para vencer (ADR 0005).
- **Como uma falha conta tentativa sem soltar o trabalho?** Um `SAVEPOINT` logo depois da trava: na exceção, a fila volta ao ponto (o que o trabalho gravou some), soma a tentativa e grava a mensagem, tudo ainda com a trava presa. Na 3ª, o trabalho e a importação ficam `Falhou`, e o reenvio do mesmo arquivo é liberado.
- **E se duas importações trouxerem a mesma venda, e a antiga for processada por último?** Vence a de maior id (a ordem de chegada). O `UPDATE … WHERE importacao_id < @importacao_id` só deixa a mais nova sobrescrever, e ela vira a dona da linha mesmo com dados iguais; senão uma importação do meio venceria depois. As gravações do mesmo tipo são serializadas por uma trava consultiva, então duas importações com chaves em comum nunca disputam a mesma chave (ADR 0010).
- **Como saber quantas linhas eram novas, atualizadas ou sem mudança, se o PostgreSQL 17 não devolve o valor antigo?** Antes de gravar, uma consulta sobre a tabela temporária com `LEFT JOIN` na tabela final conta as que não existem (novas) e as que existem, são de importação mais velha e mudaram (atualizadas). O resto é "sem mudança", o que inclui as ignoradas, de uma importação mais nova. Sob a trava, ninguém grava entre a contagem e a gravação.
- **Como testar uma falha no meio sem colocar um gancho no código?** Pelo próprio banco: o teste cria um *trigger* que lança erro enquanto o `nextval` de uma sequência for menor que N. A sequência não volta no `ROLLBACK`, então dá para falhar uma vez (e ver a nova tentativa concluir) ou sempre (e ver o `Falhou` na 3ª).
- **O que a revisão independente achou na fila?** Dois pontos que os testes pequenos não pegavam. Um arquivo de 1,5 milhão de linhas estourava o tempo limite padrão de 30 s do Npgsql nas 3 tentativas e era apagado. Agora cada comando da importação tem 10 min, configuráveis, e o estouro grava uma mensagem clara. E, com a conexão derrubada no meio, o log mostrava o erro do `ROLLBACK`, e não o motivo real. Agora a fila relança a exceção original.
- **Como o sistema decide qual transação é de qual venda?** Em duas passadas. Primeiro, pelo NSU, que é o número da transação na maquininha. Para o que sobrar, pela chave (valor, bandeira, faixa e parcelas) e pelo horário, a até 24 h. Nessa segunda passada, casa quem é o mais próximo do outro nos dois sentidos, sem empate, em rodadas até não surgir par novo (ADR 0006).
- **E os dois cafés iguais no mesmo minuto?** A loja grava só os minutos, então distâncias que diferem em até 2 min empatam. O sistema só escolhe quando a escolha não muda o resultado: dois cafés pagos casam em ordem. Se um deles foi cancelado na loja, a escolha decidiria entre "tudo certo" e "cancelada e cobrada", e por isso os dois viram "a conferir", com as transações candidatas.
- **Como garantir que a ordem das linhas não muda o resultado?** A função ordena tudo por horário e identificador antes de começar, e cada rodada olha uma fotografia do que está livre. Um teste de propriedade embaralha as vendas e as parcelas 20 vezes, com semente fixa, e compara o resultado inteiro serializado.
- **Por que o casamento fica no domínio, e não em SQL?** Porque é a regra mais delicada do sistema: em C# puro, sem banco e sem relógio, cada regra tem um teste que roda em milissegundos, e a revisão reproduziu as bordas (24 h exatas, 2 min exatos) num projeto à parte. O banco só entrega os dados do período.
- **Como não comparar todas as vendas com todas as transações?** Um dicionário pelo NSU na 1ª passada e, na 2ª, grupos por chave, com listas em ordem de horário e busca binária na janela de 24 h. O caso comum é O(n log n); o 1.6 mede com 100 mil vendas e 150 mil parcelas.
- **Por que `MidpointRounding.AwayFromZero` na taxa?** O contrato manda arredondar "meio para cima", e o `Math.Round` do .NET arredonda para o par por padrão: 4,485 viraria 4,48, e não 4,49. Um teste troca um pelo outro de propósito e falha, o que prova que a regra está coberta.
- **Como a conciliação não pega dados pela metade?** De dois jeitos. Primeiro, ela é um trabalho da mesma fila, e a consulta do `SKIP LOCKED` só a entrega quando não há importação pendente criada antes dela. Uma importação em andamento noutro processador ainda aparece pendente, então a conciliação espera, sem uma fila por tipo. Depois, ela lê as vendas, as parcelas e o contrato numa transação `REPEATABLE READ` somente leitura, numa conexão à parte: uma importação que termina no meio da leitura não aparece pela metade, e o MVCC do PostgreSQL faz isso sem travar as importações (ADR 0007).
- **E se o contrato mudar depois de uma conciliação?** Cada divergência grava a taxa e o vencimento esperados da hora, em `jsonb`. Um teste troca o contrato depois e confere que o que foi gravado não mudou: o resultado antigo continua explicável.
- **O que acontece com dois `PUT /contrato` ao mesmo tempo?** Sem cuidado, a união dos dois: com `READ COMMITTED`, o `DELETE` de um não vê as linhas que o outro acabou de inserir. A transação do `PUT` começa com `LOCK TABLE … SHARE ROW EXCLUSIVE`, que faz o segundo esperar o primeiro e não bloqueia as leituras. O teste dispara 8 `PUT` em paralelo, em 4 rodadas, e falha sem a trava.
- **Por que os erros do `PUT /contrato` são montados à mão?** Com o *binding* do framework, um campo faltando ou um JSON quebrado daria um 400 genérico em inglês. O corpo chega com tudo opcional, o que falta vira um erro no próprio campo (`condicoes[2].taxa`), e as regras do contrato vêm do `Dominio`, que devolve todos os erros de uma vez.
- **Por que o CSV não usa o CsvHelper?** O formato do Excel brasileiro (UTF-8 com BOM, `;`, vírgula decimal, sem linha `sep=`) cabe em cerca de 20 linhas testadas. E a proteção contra fórmulas do CsvHelper trataria o valor negativo (`-1,50`) como suspeito e o estragaria: a nossa só protege as colunas de texto (`id_venda` e `descricao`), com um `'` na frente (ADR 0008).
- **Como o CSV de dezenas de milhares de linhas não enche a memória?** A rota confere o tipo e a conciliação antes do primeiro byte, depois lê as divergências uma a uma (`AsAsyncEnumerable`, sem `ToList`) e escreve direto no corpo da resposta. Uma falha no meio corta o download, porque o 200 já saiu, e o teste confere as 50.001 linhas de uma conciliação com 50 mil divergências.
- **Por que a página não usa React, Angular ou Blazor?** Ela só busca e mostra: as regras estão na API, que tem testes. Três arquivos estáticos servidos pela própria API não pedem npm, *build* nem outra imagem, e qualquer pessoa lê o código sem conhecer um framework (ADR 0009).
- **Como a página se protege de XSS, se o nome do arquivo e o `id_venda` vêm de fora?** Em duas camadas. O JS nunca monta HTML com dados: tudo entra por `textContent`, então `<img src=x onerror=alert(1)>.csv` aparece como texto (conferido no navegador, com o `alert` vigiado). E a CSP `default-src 'self'` impede script em linha e de outro domínio. Ela vale só para os arquivos da página, porque o Scalar usa script em linha.
- **A página fica consultando a API o tempo todo?** Não. Ela consulta a cada 2 s só enquanto há importação ou conciliação pendente, com um `setTimeout` encadeado, e para quando tudo termina (conferido na aba de rede). Um envio ou pedido novo a religa, e uma resposta atrasada de uma consulta antiga é descartada.
- **Por que as datas não passam por `new Date`?** `new Date("2026-11-03")` é meia-noite em UTC, que no Brasil ainda é dia 2: a tabela mostraria o dia anterior. A data `aaaa-mm-dd` vira `dd/mm/aaaa` pela própria string.
- **Como você sabe que o gabarito em escala está certo?** Ele não vem do casamento que está sendo medido: o gerador decide cada divergência antes de escrever as linhas, com valores reservados que nenhum outro caso usa, e o gabarito sai dessa decisão. Testes conferem que o domínio, sobre arquivos gerados com três sementes, devolve exatamente o gabarito, e que um gabarito adulterado faz a medição sair com erro (ADR 0010).
- **Qual foi o gargalo e como você o achou?** Medi antes de mexer: o log mostrou 61 dos 74 s na gravação, e o `EXPLAIN (ANALYZE, BUFFERS)` dividiu isso ao meio, entre o gatilho da chave estrangeira e a sonda do `ON CONFLICT`. Isolei cada custo numa tabela vazia (8,8 s sem nenhum, 40,5 s com a FK, 33,4 s com o `ON CONFLICT`, 68,1 s com os dois) e descartei as hipóteses menores, cada uma com o seu número. Troquei o `ON CONFLICT` por uma trava consultiva e uma anti-junção, e a importação foi para 47 s.
- **O que a trava custa?** Duas importações do mesmo tipo gravam uma depois da outra. Para um conciliador de uso mensal isso quase não aparece, e os dados continuam certos por construção; um teste de duas importações simultâneas, com um gatilho que segura a chave comum, falha sem a trava.

## Próximos passos
- Deploy gratuito (1.7): a página pública, já com uma conciliação de exemplo.

## Como foi feito
Desenvolvido com apoio de ferramentas de IA, com as decisões e a revisão feitas por mim.

Cada incremento segue o mesmo caminho: spec, plano, desenvolvimento com teste primeiro, revisão independente e conferência real (testes contra o banco e o Compose no ar) antes de entrar na `main`.

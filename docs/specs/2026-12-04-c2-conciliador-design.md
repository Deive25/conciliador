# C2: Conciliador de Pagamentos (design)

- **Status:** aprovado pelo Arthur em 2026-12-04 (conversa e spec escrita). Depois da conversa, uma leitura independente do design levantou pontos em aberto. O empate da 2ª passada foi decidido pelo Arthur. O resto entrou como decisão de implementação: a ordem do período (§4.5), o NSU numérico, o extrato completo por NSU, o reenvio depois de falha, o lado da adquirente no contrato e a cobrança em dobro.
- **Stack:** .NET 10 (SDK 10.0.403), ASP.NET Core com Minimal APIs, Worker Service, EF Core 10 + Npgsql, PostgreSQL 17, CsvHelper, xUnit, Testcontainers, Docker Compose, GitHub Actions.

## 1. Problema e objetivo
O pequeno comércio vende no cartão e recebe da adquirente (a empresa da maquininha) o dinheiro das vendas, já descontada a taxa e em parcelas. Quase ninguém confere se o que a adquirente pagou bate com o que a loja vendeu. Uma venda que nunca foi paga, uma taxa acima do contrato, uma cobrança em dobro ou um estorno que a loja não registrou passam despercebidos.

O Conciliador recebe dois arquivos: o CSV de vendas do sistema da loja e o extrato de recebíveis da adquirente. Ele casa as vendas com as transações, confere a taxa e o prazo contratados e aponta cada divergência num relatório. A interface é a API, um CSV para o Excel e uma página simples.

No portfólio, é o segundo projeto .NET. Ele prova o que o C1 não provou:
- processamento em lote de CSV por *streaming*;
- um algoritmo de casamento testável;
- importação idempotente;
- Worker Service com fila no PostgreSQL;
- desempenho medido com arquivos grandes.

**Anti-objetivos** (falhas mesmo que "funcione"):
- o mesmo arquivo enviado duas vezes duplicar vendas ou parcelas;
- uma importação gravar só parte de um arquivo, por erro ou por queda do processo;
- um empate no casamento ser resolvido no chute, sem aviso;
- o resultado mudar com a ordem das linhas nos arquivos;
- carregar um arquivo inteiro na memória;
- copiar o layout oficial de uma adquirente real, ou usar dados reais;
- qualquer custo mensal, ou segredo no repositório.

## 2. Escolhas do Arthur (2026-12-04)
| Tema | Escolha |
|---|---|
| Arquivo da adquirente | Fictício, uma linha por parcela (extrato de recebíveis), com taxa, data de pagamento e situação |
| Casamento | Duas passadas: pelo NSU e, para o que sobrar, pelos atributos com tolerância. Empate vira "a conferir" |
| Empate na 2ª passada | O sistema só escolhe quando qualquer escolha dá o mesmo resultado; quando a escolha mudaria o resultado, vira "a conferir" (§4.5) |
| Contrato | Tabela de taxa e prazo por bandeira e modalidade, cadastrada pela API, com um contrato de exemplo |
| Saída | API (JSON), relatório CSV e uma página HTML única servida pela própria API |
| Deploy | Gratuito: Render + Neon, com o processamento dentro da API em produção e o Worker separado no Compose |
| Arquitetura | PostgreSQL como fila (`FOR UPDATE SKIP LOCKED`), pasta de entrada, gravação por `COPY` e casamento puro em C# |
| Repositório | `conciliador`, com o código do domínio e os documentos em português |

As regras das §4 a §7 foram propostas na conversa, e o Arthur não as contestou. A leitura desta spec é a confirmação final.

## 3. Abordagens consideradas
**Arquitetura do processamento:**
- **PostgreSQL como fila (escolhida).** Uma tabela de trabalhos, consumida com `FOR UPDATE SKIP LOCKED`. Não exige infraestrutura nova, roda de graça e deixa o RabbitMQ para o J2.
- **Tudo síncrono na API.** É a mais simples, mas não tem fila nem Worker, e um arquivo grande prende o pedido por muito tempo.
- **RabbitMQ + armazenamento de objetos (MinIO).** É o desenho "corporativo", mas repete a mensageria do J2, acrescenta dois contêineres e não roda de graça no deploy.

**Arquivo da adquirente:** uma linha por venda (mais simples, mas sem prazo nem parcelas) e dois arquivos, de vendas e financeiro (o mais realista, mas com um leitor e um casamento a mais). Ficou uma linha por parcela, que cobre parcelas, taxa e prazo num arquivo só.

**Casamento:** só pelo NSU não serve à loja que digita a venda sem NSU. Só por valor e data gera empates demais quando há muitas vendas de mesmo valor. Ficaram as duas passadas.

**Contrato:** taxas no `appsettings` não deixariam testar outro contrato na demonstração. Sem taxa, o projeto perderia a parte mais "financeira". Ficou a tabela cadastrada pela API.

**Saída:** só a API deixaria o recrutador apenas com a documentação. Blazor repetiria o C1. Ficou a página única.

**Deploy:** o Render cobra pelo *Background Worker*, então o processamento roda dentro da API em produção, ligado por configuração. O Worker separado (o mesmo código) roda no Compose. Ficar sem deploy deixaria o projeto sem link.

## 4. Domínio e regras
### 4.1 Conceitos
- **Venda:** uma linha do arquivo da loja, identificada pelo `id_venda`. Todas são gravadas, mas só as formas `credito` e `debito` entram no casamento.
- **Parcela:** uma linha do arquivo da adquirente, identificada pelo par (`nsu`, `parcela`).
- **Transação:** as parcelas de um mesmo NSU. Seu valor bruto é a soma dos brutos das parcelas. Ela está **estornada** quando qualquer parcela vem `ESTORNADA`; o estorno parcial fica fora do escopo. Ela é **inconsistente** quando as parcelas gravadas não são exatamente 1..`total_parcelas` ou discordam entre si, o que só acontece entre importações diferentes.
- **NSU:** comparado como número (`004512` e `4512` são o mesmo NSU) e gravado como `bigint` nas duas tabelas.
- **Faixa:** `Debito`, `CreditoAVista` (crédito em 1x), `Parcelado2a6` ou `Parcelado7a12`, calculada da modalidade e do número de parcelas.
- **Contrato:** as condições por bandeira e faixa: taxa (%) e prazo (dias).
- **Importação:** um arquivo recebido. **Conciliação:** uma execução do casamento para um período. As duas são **trabalhos** na fila.
- **Divergência:** um problema que a conciliação encontrou (§4.6).

**Bandeiras aceitas:** `VISA`, `MASTERCARD`, `ELO`, `AMEX` e `HIPERCARD`. O dinheiro é `decimal` no C# e `numeric(14,2)` no banco. As datas e horas dos dois arquivos são horários locais de São Paulo e são gravadas como vieram (`timestamp` sem fuso). Os horários do próprio sistema, como "recebida em", ficam em UTC (`timestamptz`).

### 4.2 Arquivos (layouts fictícios, versão 1)
Os dois arquivos são UTF-8 (com ou sem BOM), têm cabeçalho obrigatório com estes nomes nesta ordem e aceitam campos entre aspas. Linhas em branco são ignoradas. Cada erro é reportado com a linha, a coluna e a mensagem em português.

**Vendas da loja** (o jeito de planilha brasileira: `;`, vírgula decimal):
```
id_venda;data_hora;valor;forma;bandeira;parcelas;nsu;situacao
V-000123;03/11/2026 09:15;1.250,00;credito;VISA;3;004512;concluida
V-000124;03/11/2026 09:20;12,50;pix;;1;;concluida
```
| Coluna | Regra |
|---|---|
| `id_venda` | Texto de 1 a 40 caracteres, único no arquivo |
| `data_hora` | `dd/MM/aaaa HH:mm` |
| `valor` | De 0,01 a 999.999,99, com duas casas; o ponto de milhar é opcional |
| `forma` | `credito`, `debito`, `pix` ou `dinheiro` |
| `bandeira` | Obrigatória no cartão; vazia em `pix` e `dinheiro` |
| `parcelas` | De 1 a 12; sempre 1 fora do crédito |
| `nsu` | Opcional; até 12 dígitos |
| `situacao` | `concluida` ou `cancelada` |

**Extrato de recebíveis da adquirente** (o jeito "de máquina": `,`, centavos inteiros, datas ISO):
```
nsu,autorizacao,data_hora_venda,bandeira,modalidade,parcela,total_parcelas,final_cartao,valor_bruto_centavos,taxa_centavos,valor_liquido_centavos,data_pagamento,situacao
004512,A1B2C3,2026-11-03T09:15:42,VISA,CREDITO,1,3,4242,41668,1250,40418,2026-12-03,PAGA
```
| Coluna | Regra |
|---|---|
| `nsu` | Até 12 dígitos. No layout fictício, é único por transação |
| `autorizacao` | 6 caracteres alfanuméricos |
| `data_hora_venda` | `aaaa-MM-ddTHH:mm:ss` |
| `modalidade` | `DEBITO` ou `CREDITO` |
| `parcela`, `total_parcelas` | 1 ≤ `parcela` ≤ `total_parcelas` ≤ 12; `DEBITO` só com 1 |
| `final_cartao` | 4 dígitos |
| valores | Inteiros não negativos, com `liquido = bruto − taxa` |
| `data_pagamento` | `aaaa-MM-dd`: a data em que foi paga (`PAGA`) ou em que está prevista (`PREVISTA`) |
| `situacao` | `PAGA`, `PREVISTA` ou `ESTORNADA` |

Regras de conjunto, conferidas depois de ler o arquivo inteiro:
- o mesmo `id_venda`, ou o mesmo par (`nsu`, `parcela`), não se repete no arquivo;
- o extrato traz **todas as parcelas** de cada NSU (pagas e previstas), de 1 a `total_parcelas`;
- as parcelas de um NSU concordam em `autorizacao`, `data_hora_venda`, `bandeira`, `modalidade`, `total_parcelas` e `final_cartao`.

A documentação dos formatos fica em `docs/formatos.md`. Os arquivos de exemplo ficam em `exemplos/`, com um gabarito das divergências que eles devem produzir.

### 4.3 Importação
1. O envio grava o arquivo numa **pasta de entrada** e calcula o SHA-256 na mesma leitura, sem nunca guardar o arquivo inteiro na memória. Arquivo vazio dá 400; acima do limite configurado dá 413.
2. **Idempotência do arquivo:** o mesmo tipo com o mesmo SHA-256 devolve a importação que já existe (200), pendente ou concluída. Um índice único garante isso também com dois envios simultâneos. Uma importação que **falhou** não bloqueia o reenvio: o mesmo arquivo cria uma importação nova. Assim, uma falha passageira, como o banco fora do ar, se resolve sem uma rota de "reprocessar".
3. O Worker processa cada importação **numa transação só**:
   1. lê o arquivo linha a linha e valida cada uma;
   2. grava as linhas por `COPY` numa tabela temporária;
   3. confere as regras de conjunto (§4.2);
   4. grava nas tabelas finais com `INSERT … ON CONFLICT`;
   5. marca a importação como concluída, com as contagens.
4. **Tudo ou nada:** com qualquer linha inválida, nada é gravado. A importação fica `Falhou`, com os primeiros 100 erros e o total.
5. **Idempotência da linha:** se uma venda ou uma parcela já veio em outro arquivo, prevalece a importação que **chegou por último** (a ordem de envio, e não a de processamento). O arquivo novo atualiza a linha; o antigo é ignorado. As contagens são linhas lidas, novas, atualizadas e sem mudança.
6. **Falhas:** uma exceção inesperada desfaz a transação e soma uma tentativa. Depois de 3, o trabalho fica `Falhou`, com a mensagem. Se o processo cair, o PostgreSQL desfaz a transação e solta a trava, e o trabalho volta a ser pego, sem ficar preso como "processando". O arquivo sai da pasta quando o trabalho termina, com sucesso ou com a falha definitiva.

### 4.4 Contrato
- O contrato tem uma condição por bandeira e faixa: taxa de 0 a 20%, com duas casas, e prazo de 0 a 365 dias.
- `PUT /contrato` substitui o contrato inteiro e aceita um contrato parcial (sem todas as bandeiras e faixas). Se não houver contrato, a subida cria um de exemplo, com as 5 bandeiras e as 4 faixas.
- A taxa, o prazo e a faixa usam sempre o **lado da adquirente**: a bandeira, a modalidade, o `total_parcelas` e a `data_hora_venda` da transação. O contrato é entre a loja e a adquirente, sobre a transação dela.
- **Taxa esperada de uma parcela:** `arredondar(bruto × taxa / 100, 2 casas, meio para cima)`. A taxa cobrada é aceita com até **R$ 0,01** de diferença por parcela, a folga do arredondamento.
- **Vencimento da parcela n:** `data da venda + prazo + 30 × (n − 1)` dias corridos. Se cair no sábado ou no domingo, passa para a segunda-feira. Os feriados ficam de fora.
- A conciliação usa o contrato em vigor quando roda e grava, em cada divergência, a taxa e o vencimento esperados. Uma transação sem condição no contrato não tem a taxa nem o prazo conferidos, e o resumo conta essas transações.
- Só se comparam datas do arquivo com o contrato. Uma parcela `PREVISTA` com data já passada não é atraso: o extrato é uma fotografia, e um arquivo mais novo traz a situação atual.

### 4.5 Casamento
O casamento é uma função pura do `Dominio`. Ela recebe as vendas no cartão, as transações, o contrato e as tolerâncias e devolve os pares e as divergências. A mesma entrada, em qualquer ordem, dá o mesmo resultado: a função ordena tudo por data e hora, e depois pelo identificador, antes de começar.

1. **Período:** a conciliação vai de `de` a `ate` (datas, inclusive, no máximo 31 dias) pela data da venda. Na transação, vale a `data_hora_venda`, e não a data de pagamento. Entram como candidatas as vendas e transações de `de − 1` a `ate + 1`. Quem decide se algo é reportado:
   - num par, a data da venda da loja;
   - numa venda ou transação sem par, a própria data;
   - na taxa, no prazo e na cobrança em dobro, a data da transação.
2. **Transação inconsistente** (§4.1): fica fora do casamento e vira `AConferir`, com o motivo "parcelas inconsistentes entre importações".
3. **1ª passada, pelo NSU:** a venda com NSU casa com a transação candidata de mesmo NSU, se ela ainda estiver livre. A venda segue para a 2ª passada quando o NSU não está entre as candidatas ou quando a transação já tem par (duas vendas com o mesmo NSU).
4. **2ª passada, pelos atributos**, só com o que sobrou. Uma venda e uma transação são **candidatas** uma da outra quando têm a mesma chave (valor da venda igual ao bruto da transação, bandeira, faixa e número de parcelas) e horários a até **24 h** um do outro. Duas distâncias **empatam** quando diferem em até **2 min**, porque a loja grava só os minutos.
   1. **Pares claros:** a venda e a transação casam quando cada uma é, sem empate, a candidata mais próxima da outra. Os pares saem, e o passo se repete até não surgir par novo.
   2. **O que sobra com candidatas** forma grupos de vendas e transações ligadas pela candidatura. O sistema só escolhe quando a escolha não muda o resultado: se todas as vendas do grupo têm a mesma situação e todas as transações têm o mesmo estado de estorno, cada venda, em ordem de horário, casa com a candidata livre mais cedo. Senão, cada venda do grupo vira `AConferir`, com as transações candidatas listadas, e nenhuma delas casa.

   Exemplo: dois cafés de R$ 5,00 no mesmo minuto, ambos pagos, casam em ordem, porque qualquer escolha dá o mesmo resultado. Se um deles foi cancelado na loja, a escolha decide entre "tudo certo" e "cancelada e cobrada", e por isso o caso vira "a conferir".
5. **Depois das passadas:**
   - a venda sem par vira `VendaSemPagamento`, salvo se estiver cancelada ou num `AConferir`;
   - a transação sem par vira `PagamentoSemVenda`, salvo se estornada, citada num `AConferir` ou parecida com uma cobrança em dobro (§4.6).

   As vendas canceladas e as transações estornadas participam das duas passadas, porque é delas que saem os estornos (§4.6).
6. **Complexidade:** um dicionário pelo NSU e grupos pela chave, com listas ordenadas por horário e a janela de 24 h. No caso comum, é O(n log n), sem comparar todos com todos.

As tolerâncias (24 h, 2 min, R$ 0,01 e 10 min) ficam num objeto de configuração do domínio, com esses padrões.

### 4.6 Divergências
| Tipo | Quando | O que mostra |
|---|---|---|
| `VendaSemPagamento` | Venda no cartão, concluída e sem transação | Venda, valor |
| `PagamentoSemVenda` | Transação não estornada e sem venda | NSU, valor bruto |
| `DadosDiferentes` | Casou pelo NSU, mas o valor, as parcelas, a bandeira ou a forma não batem | Os dois lados de cada campo diferente |
| `TaxaDiferente` | Alguma parcela não estornada fora da folga de R$ 0,01 | Taxa esperada e cobrada, e a diferença total em R$ |
| `ForaDoPrazo` | Alguma parcela não estornada com pagamento depois do vencimento | Vencimento, data de pagamento e dias de atraso |
| `PossivelCobrancaEmDobro` | Transação sem par, com outra transação casada (com qualquer venda) de mesmo valor, bandeira e final do cartão, a até 10 min entre as `data_hora_venda`. Duas cobranças sem nenhuma venda são dois `PagamentoSemVenda` | Os dois NSUs |
| `EstornoSemCancelamento` | A transação foi estornada, e a venda casada está concluída | Venda, NSU, valor |
| `CanceladaECobrada` | A venda está cancelada, e a transação casada não foi estornada | Venda, NSU, valor |
| `AConferir` | Empate na 2ª passada em que a escolha mudaria o resultado, ou transação inconsistente (§4.5) | O motivo, e a venda com os NSUs candidatos ou o NSU inconsistente |

A taxa e o prazo são conferidos em toda transação não estornada e consistente do período, com ou sem par. Cada transação gera no máximo uma divergência de cada tipo. A venda cancelada sem transação e a transação estornada sem venda não são divergências.

### 4.7 Conciliação
- `POST /conciliacoes` cria um trabalho. Ele só começa depois que terminam as importações enviadas antes dele, para não conciliar dados pela metade.
- O resultado é gravado numa transação só, com o trabalho. Cada execução fica guardada; pedir de novo cria outra.
- **Resumo:**
  - vendas no cartão (quantidade e valor);
  - transações (quantidade, bruto, taxa e líquido);
  - casadas pelo NSU e pelos atributos;
  - cada tipo de divergência (quantidade e valor envolvido);
  - transações sem condição no contrato.

## 5. API e página
**Erros:** ProblemDetails (RFC 9457) com títulos em português: 400 (formato ou validação, com `errors` por campo), 404, 413 (arquivo acima do limite) e 429 (limite de pedidos, no deploy). Não há login: é um comércio só, fictício.

**Rotas** (Minimal APIs, com a validação nativa do .NET 10):
- `GET /saude`: 200 ou 503, conforme o banco;
- `POST /importacoes?tipo=vendas|recebiveis` (multipart, campo `arquivo`): 202 com `Location` para uma importação nova, 200 para a que já existia;
- `GET /importacoes` (as 50 mais recentes) e `GET /importacoes/{id}`: situação, tentativas, contagens e erros;
- `GET /contrato` e `PUT /contrato`;
- `POST /conciliacoes` com `{ de, ate }`: 202 com `Location`;
- `GET /conciliacoes` (as 50 mais recentes) e `GET /conciliacoes/{id}`: situação e, quando concluída, o resumo;
- `GET /conciliacoes/{id}/divergencias?tipo=&pagina=&tamanho=`: paginada, com tamanho até 200;
- `GET /conciliacoes/{id}/divergencias.csv?tipo=`: CSV gerado por *streaming*, com `;`, vírgula decimal e BOM, para o Excel abrir os acentos.

**Documentação:** OpenAPI nativo do ASP.NET Core 10, com a interface Scalar em `/scalar`.

**Página** (`/`, arquivos estáticos da API, sem *framework* nem *build*), com quatro áreas:
1. enviar os dois arquivos, com links para baixar os de exemplo;
2. a lista das importações, com a situação, as contagens e os erros;
3. pedir uma conciliação por período;
4. o resultado: o resumo em cartões, a tabela de divergências com filtro por tipo e paginação, e o botão para baixar o CSV.

Ela também mostra o contrato, só para leitura, com um link para editá-lo no Scalar. Enquanto houver trabalho na fila, ela consulta de novo a cada 2 s. A CSP é `default-src 'self'`, sem script em linha, e a página funciona a 375 px.

## 6. Dados e processamento
- **Tabelas:**
  - `trabalhos` (a fila: tipo, situação `Pendente`/`Concluido`/`Falhou`, tentativas, datas e erro);
  - `importacoes` (tipo, nome original, tamanho, SHA-256 com índice único por tipo, contagens e erros);
  - `vendas` (chave `id_venda`);
  - `parcelas` (chave `nsu` + `parcela`);
  - `condicoes_contrato` (chave bandeira + faixa);
  - `conciliacoes` (período e resumo);
  - `divergencias` (índice por conciliação e tipo).

  Cada venda e cada parcela guardam a importação que a gravou por último, para a regra "a mais nova vence".
- **Fila:** o processador pega o trabalho pendente mais antigo com `SELECT … FOR UPDATE SKIP LOCKED LIMIT 1`, dentro da transação do próprio trabalho. Dois processadores nunca pegam o mesmo trabalho. Sem trabalho, ele consulta de novo a cada 2 s. Uma conciliação é pulada enquanto houver importação pendente criada antes dela.
- **Onde roda:** a fila e os processadores ficam no projeto `Processamento`. O `Worker` é um *host* que só roda o processador. A API o liga por configuração (`Processamento:NaApi=true`) no deploy; no Compose, ele fica desligado na API e roda no Worker.
- **Migrations:** do EF Core, aplicadas só na subida da API (ADR do C1). O Worker não aplica migrações: ele espera que as da API estejam em dia (ajuste do plano do 1.1, porque a imagem da API não tem `curl` para um *healthcheck*).
- **Relógio:** um `TimeProvider` só, como no C1, para as datas do sistema e os testes.

## 7. Testes, desempenho e entrega
- **Unidade** (`Testes.Unidade`, sem Docker):
  - cada regra de campo dos dois arquivos;
  - cada passo do casamento e cada tipo de divergência;
  - o vencimento com fim de semana e o arredondamento da taxa;
  - a propriedade "mesma entrada em qualquer ordem, mesmo resultado";
  - o leitor devolve a primeira linha de um fluxo sem fim, o que prova que ele não carrega o arquivo.
- **Integração** (`Testes.Integracao`): a API e o processador contra um PostgreSQL 17 real (Testcontainers), cobrindo:
  - o mesmo arquivo duas vezes, inclusive em dois envios simultâneos;
  - o arquivo com erro, que não grava nada;
  - a importação mais nova, que vence em qualquer ordem de processamento;
  - dois processadores e dois trabalhos, cada um com o seu;
  - a falha forçada no meio, que não deixa nada gravado e gera nova tentativa;
  - a conciliação que espera a importação anterior;
  - os arquivos de exemplo, que dão exatamente o gabarito;
  - o CSV e os ProblemDetails.
- **Desempenho:** um **gerador de massa com gabarito** (semente fixa, divergências injetadas em proporções conhecidas) e uma medição reproduzível por um comando. Metas na máquina de desenvolvimento (12 núcleos, 16 GB):
  - importar **1 milhão de parcelas** em até 60 s, com a memória do processo abaixo de 300 MB o tempo todo;
  - conciliar um mês com **100 mil vendas e 150 mil parcelas** em até 20 s, com o resultado igual ao gabarito.

  Os testes de desempenho rodam sob demanda, com um filtro, e não no CI. Os números, a máquina e o que foi otimizado vão para o README.
- **CI** (GitHub Actions): `push` só na `main` e em `pull_request`, com build, testes e o build da imagem Docker.
- **Um comando:** `docker compose up` sobe o PostgreSQL, a API e o Worker, com o contrato de exemplo.
- **README:** as seções do C1:
  - problema;
  - diagrama;
  - como rodar;
  - formatos;
  - decisões;
  - desempenho;
  - roteiro de entrevista;
  - próximos passos;
  - como foi feito, com a declaração do uso de IA ("Desenvolvido com apoio de ferramentas de IA, com as decisões e a revisão feitas por mim.").

## 8. Fora do escopo
- login, várias lojas ou várias adquirentes numa instância;
- o extrato bancário (a terceira ponta: o que caiu na conta);
- antecipação de recebíveis e as taxas dela, aluguel da maquininha e outras tarifas;
- estorno parcial e *chargeback* com disputa;
- feriados no prazo e vigência (histórico) do contrato;
- layouts reais (de adquirentes, CNAB) e planilhas do Excel na entrada;
- SFTP, notificações e `LISTEN/NOTIFY` (próximo passo para a fila acordar na hora);
- listar os pares casados (o resumo conta, mas não lista);
- chave de idempotência no `POST /conciliacoes`.

## 9. Roteiro
⚑ = exige aprovação do Arthur antes de começar. Cada incremento tem um plano curto em `docs/planos/`, escrito quando o anterior termina.

| Inc. | Entrega | Critério de aceitação |
|---|---|---|
| **1.1** | Esqueleto: solução (`Dominio`, `Processamento`, `Api`, `Worker`, `Testes.Unidade`, `Testes.Integracao`), EF Core + PostgreSQL com a primeira migração, `/saude`, ProblemDetails, OpenAPI + Scalar, Dockerfile, Compose (banco, API e Worker) e CI | `dotnet test` verde (unidade + integração com Testcontainers); `docker compose up` responde 200 em `/saude`, e o Worker sobe e se conecta ao banco; CI verde no primeiro PR |
| 1.2 | Leitura dos dois arquivos por *streaming* (§4.2), no domínio, com os erros por linha e coluna; arquivos de exemplo com gabarito; `docs/formatos.md` | Um teste por regra de campo; os exemplos leem sem erro; o leitor devolve a primeira linha de um fluxo sem fim |
| 1.3 | Importação idempotente e a fila (§4.3, §6): envio para a pasta de entrada com SHA-256, trabalhos com `SKIP LOCKED`, processador numa transação (`COPY` + `ON CONFLICT`), `GET /importacoes` | Mesmo arquivo → 200 com a mesma importação, também em dois envios simultâneos; arquivo com erro não grava nada; a mais nova vence em qualquer ordem; dois processadores nunca pegam o mesmo trabalho; falha no meio → nada gravado e nova tentativa (até 3) |
| 1.4 | Contrato e casamento, o núcleo (§4.4 a §4.7): `GET/PUT /contrato` com o exemplo, as duas passadas e as 9 divergências no domínio, o trabalho de conciliação e o resumo | Um teste por regra e por divergência; mesma entrada em qualquer ordem → mesmo resultado; os exemplos dão exatamente o gabarito; a conciliação espera a importação anterior |
| 1.5 | Relatório e página (§5): divergências paginadas e filtradas, CSV por *streaming* e a página única | O CSV abre no Excel com os acentos; a página foi conferida no navegador, no desktop e a 375 px, sem erro no console nem violação de CSP |
| 1.6 | Desempenho (§7): gerador com gabarito, medição reproduzível e otimização do gargalo medido | As duas metas cumpridas e o gabarito conferido em escala; os números estão no README |
| 1.7 ⚑ | Deploy gratuito (Render + Neon): processamento na API, demonstração redefinida a cada subida e já com uma conciliação de exemplo, limite de tamanho do arquivo e de pedidos por IP; README final | Link público: a página abre com o resultado de exemplo, e um envio novo é processado e conciliado |

## 10. Deixado para quem implementa
- Nomes de classes, pastas internas e a forma dos DTOs, desde que sigam as rotas, os códigos e as regras acima.
- Como ler o *multipart* sem guardar o arquivo na memória, e como contar as linhas novas, as atualizadas e as sem mudança no `ON CONFLICT`.
- O nome do arquivo na pasta de entrada e a limpeza de arquivos órfãos, desde que nunca exista trabalho sem arquivo.
- As mensagens de erro exatas, em português.
- Os limites de produção (tamanho do arquivo e pedidos por IP), definidos no plano do 1.7.

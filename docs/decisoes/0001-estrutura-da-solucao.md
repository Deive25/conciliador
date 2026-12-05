# 0001. Estrutura da solução

Status: aceita · Incremento 1.1 · 2026-12-04

## Contexto
O Conciliador tem regras de domínio que precisam de testes rápidos e sem banco (vencimento, casamento das vendas com as transações). Ao mesmo tempo, o processamento da fila precisa rodar no Worker do Compose e, no deploy gratuito, dentro da API: o Render cobra pelo *Background Worker*.

## Decisão
- **`Dominio`** não depende de nada (nem EF Core, nem ASP.NET) (ajustado pelo ADR 0003: a única dependência é o CsvHelper, para ler os arquivos). As regras são testadas em `Testes.Unidade`, sem Docker.
- **`Processamento`** guarda o EF Core, o `DbContext`, as migrações e o processador de trabalhos. A API e o Worker o compartilham, então há um só código para os dois.
- **`Api`** usa Minimal APIs, e não controllers: neste projeto há poucas rotas, e cada uma cabe num grupo de arquivos pequeno. (O C1 já mostra os controllers.)
- **`Worker`** é só um *host* que chama `AddProcessamento` e roda.
- **Onde o processador roda:** no Worker, no Compose; dentro da API, no deploy, ligado pela chave `Processamento:NaApi` (desligada por padrão).
- **Testes:** `Testes.Unidade` (sem Docker) e `Testes.Integracao` (API e processador contra um PostgreSQL real, em container).

## Alternativas consideradas
- **Clean Architecture completa** (Aplicacao, Infraestrutura): neste tamanho, as camadas extras só repassariam chamadas.
- **Processador só na API:** é o mais simples, mas deixaria o projeto sem o Worker Service, que é parte do que ele quer demonstrar.
- **Processador só no Worker:** exigiria um segundo serviço pago no deploy.

## Consequências
- Os testes de regra rodam em milissegundos.
- O mesmo código roda nos dois lugares, e a diferença é só uma chave de configuração.
- **Pior:** com o `Dominio` sem EF Core, as entidades precisam de mapeamento explícito no `Processamento`, o que dá um pouco mais de código.
- **Pior:** com o processador dentro da API, o processamento de um arquivo grande compete com os pedidos HTTP no mesmo processo (aceitável numa demonstração).

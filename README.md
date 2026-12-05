# Conciliador de Pagamentos

O pequeno comércio vende no cartão e recebe da adquirente (a empresa da maquininha) o dinheiro das vendas, já descontada a taxa e em parcelas. Quase ninguém confere se o que foi pago bate com o que foi vendido: uma venda nunca paga, uma taxa acima do contrato, uma cobrança em dobro ou um estorno não registrado passam despercebidos.

O Conciliador recebe o CSV de vendas da loja e o extrato de recebíveis da adquirente, casa as vendas com as transações, confere a taxa e o prazo do contrato e aponta cada divergência num relatório. O desenho completo está em [`docs/specs/2026-12-04-c2-conciliador-design.md`](docs/specs/2026-12-04-c2-conciliador-design.md).

## Estado
Projeto em construção, por incrementos (a lista está na §9 da spec).

- **1.1 Esqueleto (em andamento):** solução .NET 10, a regra do vencimento da parcela, o banco com a migração inicial, `/saude`, erros em ProblemDetails, OpenAPI com Scalar, o Worker que espera o banco, Docker Compose e CI.
- Ainda não existem: leitura dos arquivos, importação, casamento e relatório (1.2 em diante).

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
- Sem o `.env` (ou sem a senha), o Compose para com "Defina POSTGRES_PASSWORD no .env".
- Para apagar tudo, inclusive os dados: `docker compose down -v`.

## Como testar
```bash
dotnet test
```
Os testes de integração sobem um PostgreSQL 17 num container (Testcontainers), então o Docker precisa estar aberto. Os testes de unidade (`tests/Conciliador.Testes.Unidade`) não usam Docker.

## Estrutura
- `src/Conciliador.Dominio`: regras puras, sem dependências (hoje, o vencimento da parcela).
- `src/Conciliador.Processamento`: EF Core, migrações e o processador de trabalhos, compartilhados pela API e pelo Worker.
- `src/Conciliador.Api`: Minimal APIs, `/saude`, ProblemDetails e a documentação.
- `src/Conciliador.Worker`: um *host* que só roda o processador.

## Decisões
- [0001. Estrutura da solução](docs/decisoes/0001-estrutura-da-solucao.md)
- [0002. Migrações na API e Worker que espera](docs/decisoes/0002-migracoes-na-api-e-worker-que-espera.md)

## Como foi feito
Desenvolvido com apoio de ferramentas de IA, com as decisões e a revisão feitas por mim.

Cada incremento segue o mesmo caminho: spec, plano, desenvolvimento com teste primeiro, revisão independente e conferência real (testes contra o banco e o Compose no ar) antes de entrar na `main`.

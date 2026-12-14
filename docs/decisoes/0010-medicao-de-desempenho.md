# 0010. Medição de desempenho e a gravação sem `ON CONFLICT`

Status: aceita · Incremento 1.6 · 2026-12-14

## Contexto
A spec promete importar 1 milhão de parcelas em até 60 s e conciliar 100 mil vendas e 150 mil parcelas em até 20 s, com o processador abaixo de 300 MB. Sem um número reproduzível, "rápido" é opinião. A primeira medição mostrou a importação em 74,1 s (pior de 3).

## Decisão
- **Uma ferramenta, não um teste** (`ferramentas/Conciliador.Medicao`): `gerar` cria os arquivos e `medir` roda o cenário, só em `Release`. Cada repetição sobe um PostgreSQL 17 novo, então nada de uma rodada contamina a outra. A meta vale para o **pior de 3**.
- **O gabarito vem da construção:** o gerador decide cada divergência antes de escrever as linhas (valores reservados que nenhum outro caso usa), então a resposta certa não depende do casamento que está sendo medido. A ferramenta compara o resultado da conciliação com ele, e uma medição rápida mas errada sai com código 1.
- **O tempo por etapa vai para o log** (leitura e `COPY`, regras de conjunto, gravação), uma linha por trabalho, e o relatório o lê de lá.
- **O gargalo foi achado com `EXPLAIN (ANALYZE, BUFFERS)`** da gravação (63 s, tabela vazia): o gatilho da chave estrangeira (uma chamada por linha) levava 29 s, e o `INSERT … ON CONFLICT` outros 30 s. Isolando cada um, em tabela vazia:

| Variante | Tempo |
|---|---|
| `INSERT` simples, sem FK | 8,8 s |
| `INSERT` simples, com FK | 40,5 s |
| `ON CONFLICT`, sem FK | 33,4 s |
| `ON CONFLICT`, com FK | 68,1 s |

- **Hipóteses descartadas, cada uma com o seu número:** `ANALYZE` da temporária 57,6 s contra 63,0 s (o plano não muda); tirar o `RETURNING` e a junção das contagens, 59,4 s; `work_mem` de 64 MB, 58,1 s; `ON CONFLICT DO NOTHING`, 59,9 s. Todas juntas não passariam de 56 a 58 s só na gravação.
- **Escolha: anti-junção sob trava consultiva.** A gravação pega `pg_advisory_xact_lock` (uma chave para vendas, outra para parcelas) e roda três comandos: as contagens, um `UPDATE … FROM` das linhas existentes de importação mais velha e um `INSERT … WHERE NOT EXISTS`. A trava solta sozinha no `COMMIT` ou no `ROLLBACK`; no `READ COMMITTED` cada comando vê o que a importação anterior gravou, então a corrida que o `ON CONFLICT` cobria deixa de existir. "A mais nova vence", o tudo-ou-nada e as contagens são os mesmos.
- **A FK fica, de propósito:** ela garante no banco que toda linha pertence a uma importação, e custa uma vez só, o que a anti-junção já paga.
- **Resultado:** a importação de 1 M foi de 74,1 s para 47,4 s (pior) e de 72,8 s para 46,1 s (mediana); a gravação, de 61,3 s para 31,5 s. A conciliação ficou em 2,9 s e o gabarito confere.

## Alternativas consideradas
- **Testes xUnit com limite de tempo:** dependem da máquina e do dia, e não separam o tempo por etapa.
- **BenchmarkDotNet:** ótimo para um método; aqui o que importa é o trabalho inteiro com banco, arquivo e memória.
- **Teste de carga por HTTP:** mede o envio e a rede, não o processamento.
- **Tirar a FK:** a gravação cairia para uns 33 s, mas o banco deixaria de garantir a origem de cada linha.
- **Aceitar os 74 s:** a meta é da spec; mudá-la para caber o resultado esconderia o problema.

## Consequências
- **Pior:** duas importações do mesmo tipo passam a gravar em fila (a trava). Um teste com duas importações de chave em comum, ao mesmo tempo, confere que as duas concluem sem tentativa e que a mais nova vence; sem a trava ele falha com violação de unicidade.
- Este ADR atualiza o 0005 na gravação: o `ORDER BY` do `INSERT` deixa de ser o que evita *deadlock*, e a contagem de novas, atualizadas e sem mudança sai de uma consulta com `LEFT JOIN` antes da gravação, sem o `xmax`.
- A medição roda dentro do processo, com o coletor de lixo de estação de trabalho, como o Worker. É uma máquina só (i5-10400F, Docker Desktop): os números valem como comparação, não como promessa.

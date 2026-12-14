# 0005. Fila no PostgreSQL e importação com `COPY`

Atualizado pelo ADR 0010: a gravação deixou o `ON CONFLICT`.

Status: aceita · Incremento 1.3, parte 2 · 2026-12-07

## Contexto
Cada arquivo vira um trabalho que precisa rodar uma vez, por qualquer número de processadores, sem deixar meia importação gravada. Quando uma venda ou uma parcela vem em dois arquivos, vence o que chegou por último, mesmo que seja processado antes.

## Decisão
- **Uma transação por trabalho, com `FOR UPDATE SKIP LOCKED`.** O processador pega o pendente mais antigo e mantém a trava até o `COMMIT`. Outro processador pula a linha travada e pega a próxima (ou volta sem trabalho). Se o processo cair, o PostgreSQL desfaz a transação e solta a trava: o trabalho volta como estava, sem ficar "processando", e a queda não conta tentativa.
- **`SAVEPOINT` para contar a tentativa.** Logo depois de pegar o trabalho, a fila cria um `SAVEPOINT`. Numa exceção inesperada, ela volta ao ponto (desfaz tudo o que o trabalho gravou), limpa o `ChangeTracker`, soma a tentativa e grava a mensagem, tudo com a trava ainda presa. Na 3ª tentativa, o trabalho e a importação ficam `Falhou`. Cancelamento do host e falha do próprio banco (o `ROLLBACK TO SAVEPOINT` também falha) sobem como exceção e não contam.
- **`COPY` binário + `INSERT … ON CONFLICT`.** Cada linha válida vai por `COPY` para uma tabela temporária (`ON COMMIT DROP`), uma por vez. As regras de conjunto rodam em SQL sobre ela, e os erros também ficam no banco: só os 100 primeiros e o total vêm para a memória. Sem erro, `INSERT … SELECT … ORDER BY chave ON CONFLICT DO UPDATE` grava nas tabelas finais; o `ORDER BY` faz dois processadores travarem as linhas na mesma ordem, o que evita *deadlock*.
- **A mais nova vence pelo id da importação.** O `WHERE tabela.importacao_id < EXCLUDED.importacao_id` do `ON CONFLICT` só deixa uma importação mais nova sobrescrever. Com dados iguais, a mais nova também vira a dona da linha; senão uma do meio venceria depois.
- **Contagens num comando só.** O PostgreSQL 17 não devolve o valor antigo no `RETURNING`. Uma CTE lê as linhas existentes (e se os dados são iguais) antes do `INSERT`, e `xmax = 0` no `RETURNING` separa a linha inserida da atualizada. Sem mudança é o que sobra de lidas − novas − atualizadas.

## Alternativas consideradas
- **Coluna "processando" com prazo:** se o processo cai, o trabalho fica preso até o prazo vencer, e é preciso escolher um prazo. A trava da transação some sozinha com a conexão.
- **RabbitMQ:** resolveria a fila, mas é outro serviço para operar e o estado do trabalho teria de ficar em dois lugares. Fica para o J2.
- **`LISTEN/NOTIFY`:** acordaria o processador na hora, em vez da espera de 2 s. Fica para depois (spec §8).

## Consequências
- Não há espera entre as tentativas: uma falha passageira gasta as 3 em sequência. Se o banco cai, nada é gasto, mas o erro de um trabalho que falha de verdade volta em segundos.
- As contagens são exatas sem concorrência. Com duas importações da mesma chave processadas ao mesmo tempo, elas podem errar entre "atualizada" e "sem mudança"; os dados finais não erram nunca.
- Um trabalho em andamento segura uma transação aberta pelo tempo do arquivo inteiro. Com arquivos de 1 milhão de linhas isso pesa, e o 1.6 mede.
- Um arquivo já apagado da pasta falha com a mensagem clara depois das 3 tentativas, sem derrubar o processador.
- Cada comando da importação (e cada `COPY`) tem tempo limite de 10 min por padrão, configurável em `Importacao:TempoLimiteDoComando` (o padrão de 30 s do Npgsql estourava com arquivos de centenas de milhares de linhas). Ao estourar, a mensagem do trabalho cita a chave e a tentativa conta. O desempenho com arquivos grandes fica para o 1.6.

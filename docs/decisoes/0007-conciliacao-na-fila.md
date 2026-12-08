# 0007. Conciliação na fila, com retrato e o esperado gravado

Status: aceita · Incremento 1.4, parte 2 · 2026-12-08

## Contexto
A conciliação de um período lê as vendas, as parcelas e o contrato e grava as divergências. Ela não pode conciliar dados pela metade: as importações enviadas antes do pedido têm de terminar antes, e uma importação que termina no meio da leitura não pode aparecer só em parte. O contrato pode mudar depois, e o que já foi conciliado precisa continuar explicável.

## Decisão
- **A conciliação é um trabalho da mesma fila** (ADR 0005), com o mesmo `SKIP LOCKED`, o `SAVEPOINT` e as 3 tentativas. A fila despacha pelo tipo: só a importação tem arquivo para apagar.
- **A espera fica na própria consulta da fila.** Uma conciliação só é pega quando não há importação `Pendente` com id menor. Uma importação em andamento noutro processador ainda aparece `Pendente` para quem consulta, então a conciliação espera por ela. Uma importação que falhou, ou uma criada depois, não segura nada.
- **Um retrato só para ler.** A conciliação lê numa transação `REPEATABLE READ` e `READ ONLY`, numa conexão à parte, e grava o resultado na transação do trabalho. O retrato não trava as importações: é o MVCC do PostgreSQL.
- **O contrato é uma tabela, trocada inteira.** O `PUT /contrato` valida tudo antes e troca as condições numa transação que começa com `LOCK TABLE condicoes_contrato IN SHARE ROW EXCLUSIVE MODE`. A API cria o contrato de exemplo depois das migrações, só se a tabela estiver vazia.
- **Cada divergência grava o esperado.** A taxa e o vencimento calculados pelo contrato da hora ficam no `detalhe` (`jsonb`), e o resumo também.

## Alternativas consideradas
- **Travar as tabelas** (`LOCK TABLE vendas, parcelas IN SHARE MODE`) durante a leitura: daria a mesma consistência, mas as importações esperariam a conciliação terminar.
- **Uma fila por tipo:** a espera viraria coordenação entre duas filas, e um processador ocioso numa não ajudaria a outra.
- **Recalcular a taxa esperada a cada consulta:** gravaria menos, mas um `PUT /contrato` mudaria, sem aviso, o resultado de uma conciliação antiga.
- **O `PUT` sem a trava:** com `READ COMMITTED`, o `DELETE` de um `PUT` não vê as linhas que outro acabou de inserir, e dois `PUT` simultâneos dariam a união dos contratos ou um erro de chave repetida.

## Consequências
- Uma importação travada ou com tentativas sobrando segura todas as conciliações pedidas depois dela, até concluir ou falhar 3 vezes.
- Cada conciliação usa duas conexões ao mesmo tempo: a do trabalho e a do retrato.
- Dois `PUT /contrato` simultâneos não se misturam: o segundo espera o primeiro e depois vence.
- **Pior:** o resultado de uma conciliação reflete o contrato da hora em que ela rodou, e não o da data das vendas. A vigência do contrato fica fora (spec §8).

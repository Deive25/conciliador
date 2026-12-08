# 0006. Casamento em duas passadas no domínio

Status: aceita · Incremento 1.4, parte 1 · 2026-12-07

## Contexto
A conciliação precisa ligar cada venda da loja a uma transação da adquirente. Nem toda venda tem NSU (a loja digita), a loja grava só os minutos, e há vendas iguais no mesmo minuto, como dois cafés. O resultado não pode mudar com a ordem das linhas nem escolher no chute (anti-objetivos da spec), e o 1.6 vai conciliar 100 mil vendas com 150 mil parcelas em até 20 s.

## Decisão
- **Uma função pura no `Dominio`** (`Conciliacao.Executar`). Ela recebe o período, as vendas, as parcelas, o contrato e as tolerâncias e devolve os pares, as divergências e o resumo. Não usa banco, arquivo nem relógio, então cada regra se testa em milissegundos.
- **Ordem fixa antes de tudo.** As vendas vão por (horário, `id_venda`), as transações por (horário, NSU) e as divergências por (data, tipo, `id_venda`, NSUs). Um teste de propriedade embaralha as vendas e as parcelas 20 vezes e compara o resultado inteiro.
- **1ª passada pelo NSU**, com um dicionário. **2ª passada pelos atributos**, separada por chave (valor, bandeira, faixa e parcelas). Dentro da chave, listas em ordem de horário e busca binária na janela de 24 h, sem comparar todos com todos.
- **Pares claros em rodadas.** Casa quem é, sem empate de até 2 min, o mais próximo do outro, nos dois sentidos, e a rodada se repete até não surgir par novo. Cada rodada olha uma fotografia do que está livre, então a ordem da varredura não muda nada.
- **O grupo que sobra só decide quando a escolha não muda o resultado.** No grupo homogêneo, cada venda casa em ordem com a candidata livre mais cedo. No grupo misto, cada venda vira `AConferir` com as candidatas, e nada casa.
- **Cada divergência guarda o esperado.** O detalhe de cada tipo é um record serializável, com a taxa e o vencimento calculados pelo contrato do momento.

## Alternativas consideradas
- **Só pelo NSU:** não serve à loja que digita a venda sem NSU.
- **"O mais próximo primeiro", guloso:** é simples, mas o resultado depende de quem é visitado primeiro, e o empate dos dois cafés vira chute sem aviso.
- **Emparelhamento ótimo** (algoritmo húngaro, a menor soma das distâncias): decide todo empate, inclusive quando a escolha muda o veredito, custa O(n³) num grupo grande e é difícil de explicar ao lojista.
- **O casamento em SQL:** ficaria perto dos dados, mas as rodadas e os grupos são difíceis de escrever e de testar sem banco.

## Consequências
- O casamento roda em memória com os dados do período. O arquivo nunca é carregado inteiro, mas um mês de vendas e parcelas é.
- O caso comum é O(n log n). Uma chave com milhares de vendas iguais no mesmo dia pede muitas rodadas e varreduras longas. O 1.6 mede.
- Um grupo misto grande lista todas as candidatas em cada venda, então a saída cresce com o grupo. Essa é a regra.
- **Pior:** o valor da `TaxaDiferente` é a diferença líquida (cobrada − esperada) de todas as parcelas, ou seja, o que a loja pagou a mais. Com erros de sinais opostos, ele pode dar zero, mas a divergência continua, e o detalhe lista as parcelas fora da folga.

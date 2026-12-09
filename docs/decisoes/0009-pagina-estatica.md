# 0009. A página: arquivos estáticos, sem framework, com CSP e `textContent`

Status: aceita · Incremento 1.5, parte 2 · 2026-12-09

## Contexto
O conciliador precisa de uma tela para quem avalia o projeto: enviar os arquivos, pedir a conciliação e ler o resultado. É uma página só, que busca e mostra; as regras estão na API, que tem testes. Os textos que ela mostra vêm de arquivos de fora (o nome do arquivo e o `id_venda` são texto livre).

## Decisão
- **Três arquivos estáticos** em `src/Conciliador.Api/wwwroot/` (`index.html`, `app.js` como módulo e `estilo.css`), servidos pela própria API com `UseDefaultFiles` e `UseStaticFiles`. Sem npm, sem *build* e sem CDN.
- **CSP `default-src 'self'` só nos arquivos da página**, pelo `OnPrepareResponse`. O Scalar usa script em linha e fica de fora; as rotas JSON não precisam dela.
- **Tudo que vem da API entra por `textContent`**, nunca por `innerHTML`, e o HTML não tem `style=` nem `on…=`. Um nome de arquivo `<img src=x onerror=alert(1)>.csv` aparece como texto, com ou sem a CSP. Um teste trava a volta de `innerHTML` e de estilo ou evento em linha.
- **A consulta a cada 2 s** (`setTimeout` encadeado) só roda enquanto há importação ou conciliação `pendente`, e um envio ou pedido novo a religa.
- **Os exemplos** ficam só em `exemplos/`, são copiados para a saída pelo `.csproj` e servidos em `/exemplos/`, com um botão "Enviar os exemplos".

## Alternativas consideradas
- **Blazor:** o C1 já mostra Blazor; aqui ele traria o *runtime* inteiro para uma tela que só lista dados.
- **SPA com *build* (React, Angular):** npm, uma etapa de compilação e outra imagem para manter, sem regra nenhuma no cliente.
- **Páginas Razor:** renderização no servidor e formulários a cada clique; a consulta enquanto há trabalho pendente ficaria mais desajeitada.

## Consequências
- A imagem Docker só ganha três arquivos e os exemplos, e quem lê o código entende a página sem conhecer um framework.
- Não há teste de JS: a conferência no navegador (desktop e 375 px) cobre a página, e os testes de integração conferem os arquivos, os tipos e a CSP.
- **Pior:** a montagem dos elementos é verbosa (`criar('td', { texto })`), e qualquer tela nova repete esse trabalho à mão.

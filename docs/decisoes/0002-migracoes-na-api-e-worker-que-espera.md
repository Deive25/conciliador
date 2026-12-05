# 0002. Migrações na API e Worker que espera

Status: aceita · Incremento 1.1 · 2026-12-04

## Contexto
O esquema evolui por migrações do EF Core, e é preciso decidir quem as aplica. `docker compose up` sobe o banco, a API e o Worker ao mesmo tempo, e o Worker não pode consultar tabelas que ainda não existem. A imagem `aspnet` não tem `curl`, então um *healthcheck* HTTP na API exigiria mexer na imagem.

## Decisão
- Só a **API** aplica as migrações, na subida (`MigrateAsync` antes do `Run`), como no C1. A opção `Banco:AplicarMigracoesNaSubida` (padrão `true`) permite desligar.
- O **Worker nunca migra**. Na subida, o processador tenta a cada `Processamento:IntervaloDeEspera` (padrão 2 s) até o banco responder e não haver migração pendente. Ele registra "Aguardando o banco…" ou "Aguardando as migrações da API…" e, por fim, "Processador pronto.". Se o banco cair no meio da espera, ele continua tentando, sem derrubar o processo.
- No Compose, o Worker só depende de a API ter **iniciado**, e não de ela estar saudável. A espera fica no código do próprio Worker.
- Isto ajusta a spec §6: "o Worker espera a API ficar saudável" passou a "o Worker espera as migrações aplicadas pela API".

## Alternativas consideradas
- **`depends_on` com *healthcheck* HTTP na API:** exige instalar `curl` na imagem ou escrever um programa de verificação, e só vale no Compose. A espera no código vale em qualquer ambiente.
- **O Worker também migra:** dois processos migrando juntos disputam o bloqueio do banco, e a responsabilidade ficaria duplicada.
- **Um serviço de migração à parte (*job*):** é o desenho correto com várias instâncias, mas é uma peça a mais para um projeto de uma API só.

## Consequências
- `docker compose up` entrega tudo pronto e sem passo manual, em qualquer ordem de subida.
- O comportamento é testável sem Docker Compose: um teste cria um banco sem migrações, vê o aviso, aplica as migrações e vê o "Processador pronto.".
- **Pior:** a conta do banco da API precisa de permissão para alterar o esquema.
- **Pior:** uma migração com erro derruba a API, e o Worker fica esperando para sempre, só com o aviso no log.
- **Pior:** com mais de uma instância da API, as duas migrariam ao mesmo tempo. Aceitável com uma instância; o caminho seria um *job* de migração.

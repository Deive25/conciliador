// A página só busca e mostra: as regras estão na API.
// Tudo que vem da API entra na tela por textContent (nunca por HTML), então um nome de arquivo
// ou um id_venda com "<img onerror=...>" aparece como texto.

const INTERVALO_MS = 2000;
const TAMANHO_DA_PAGINA = 20;
const ERRO_DE_REDE = 'Não foi possível falar com a API. Tente de novo.';

const TIPOS_DE_DIVERGENCIA = {
  VendaSemPagamento: 'Venda sem pagamento',
  PagamentoSemVenda: 'Pagamento sem venda',
  DadosDiferentes: 'Dados diferentes',
  TaxaDiferente: 'Taxa diferente',
  ForaDoPrazo: 'Fora do prazo',
  PossivelCobrancaEmDobro: 'Possível cobrança em dobro',
  EstornoSemCancelamento: 'Estorno sem cancelamento',
  CanceladaECobrada: 'Cancelada e cobrada',
  AConferir: 'A conferir',
};

const FAIXAS = {
  Debito: 'Débito',
  CreditoAVista: 'Crédito à vista',
  Parcelado2a6: 'Crédito de 2 a 6 parcelas',
  Parcelado7a12: 'Crédito de 7 a 12 parcelas',
};

const SITUACOES = { pendente: 'Na fila…', concluido: 'Concluído', falhou: 'Falhou' };
const TIPOS_DE_ARQUIVO = { vendas: 'Vendas', recebiveis: 'Extrato' };

const moeda = new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' });
const inteiro = new Intl.NumberFormat('pt-BR');
const percentual = new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

// ---------- Utilidades ----------

const $ = (id) => document.getElementById(id);

/** Cria um elemento. Os textos entram por textContent. */
function criar(tag, { texto, classe, atributos } = {}, ...filhos) {
  const elemento = document.createElement(tag);
  if (texto !== undefined && texto !== null) elemento.textContent = texto;
  if (classe) elemento.className = classe;
  for (const [nome, valor] of Object.entries(atributos ?? {})) elemento.setAttribute(nome, valor);
  elemento.append(...filhos);
  return elemento;
}

const celula = (texto, classe) => criar('td', { texto, classe });

function substituir(pai, ...filhos) {
  pai.replaceChildren(...filhos);
}

/** "2026-11-03" vira "03/11/2026" pela própria string: new Date("2026-11-03") é meia-noite UTC e mostraria o dia anterior no Brasil. */
function formatarData(texto) {
  const [ano, mes, dia] = String(texto).slice(0, 10).split('-');
  return `${dia}/${mes}/${ano}`;
}

/** "1 divergência", "2 divergências". */
function contar(quantidade, singular, plural) {
  return `${inteiro.format(quantidade)} ${quantidade === 1 ? singular : plural}`;
}

function rotuloDoTipo(tipo) {
  return TIPOS_DE_DIVERGENCIA[tipo] ?? tipo;
}

function mostrarMensagem(texto, comErro = false) {
  const aviso = $('mensagem');
  aviso.textContent = texto;
  aviso.classList.toggle('com-erro', comErro);
}

/** Chama a API. Devolve { ok, status, dados }; falha de rede vira uma exceção com texto em português. */
async function chamar(url, opcoes) {
  let resposta;
  try {
    resposta = await fetch(url, opcoes);
  } catch {
    throw new Error(ERRO_DE_REDE);
  }
  const dados = await resposta.json().catch(() => null);
  return { ok: resposta.ok, status: resposta.status, dados };
}

/** Os textos de um ProblemDetails: os erros por campo ou, sem eles, o detalhe (ou o título). */
function textosDoProblema(dados, status) {
  if (dados?.errors) return Object.values(dados.errors).flat();
  return [dados?.detail ?? dados?.title ?? `Erro ${status}.`];
}

// ---------- Estado ----------

let importacoes = [];
let conciliacoes = [];
let conciliacaoEscolhida = null;
let temporizador = null;
let rodadaDasListas = 0;
const importacoesAbertas = new Set();
const estado = { chaveDoResultado: '', tipo: '', pagina: 1, totalDePaginas: 1, pedido: 0 };

const haTrabalhoPendente = () =>
  importacoes.some((i) => i.situacao === 'pendente') || conciliacoes.some((c) => c.situacao === 'pendente');

// ---------- Consulta a cada 2 s, só enquanto houver trabalho pendente ----------

/** Agenda a próxima consulta se houver trabalho pendente (ou, depois de uma falha de rede, para tentar de novo). */
function agendar(tentarDeNovo = false) {
  clearTimeout(temporizador);
  temporizador = null;
  if (!tentarDeNovo && !haTrabalhoPendente()) return;
  temporizador = setTimeout(async () => {
    temporizador = null;
    await atualizarListas();
  }, INTERVALO_MS);
}

async function atualizarListas() {
  const rodada = ++rodadaDasListas;
  try {
    const [lidasImportacoes, lidasConciliacoes] = await Promise.all([chamar('/importacoes'), chamar('/conciliacoes')]);
    if (rodada !== rodadaDasListas) return; // uma consulta mais nova já está a caminho e vai agendar a próxima
    if (lidasImportacoes.ok) {
      const mudou = JSON.stringify(lidasImportacoes.dados) !== JSON.stringify(importacoes);
      importacoes = lidasImportacoes.dados;
      if (mudou) mostrarImportacoes();
    }
    if (lidasConciliacoes.ok) {
      const mudou = JSON.stringify(lidasConciliacoes.dados) !== JSON.stringify(conciliacoes);
      conciliacoes = lidasConciliacoes.dados;
      if (mudou) mostrarConciliacoes();
      mostrarResultado();
    }
  } catch (erro) {
    if (rodada !== rodadaDasListas) return;
    mostrarMensagem(erro.message, true);
    agendar(true);
    return;
  }
  agendar();
}

// ---------- Envio ----------

function desfechoDoEnvio(nome, texto, comErro) {
  return criar('li', { classe: comErro ? 'com-erro' : '', texto: `${nome}: ${texto}` });
}

async function enviarArquivo(tipo, arquivo, nome) {
  const formulario = new FormData();
  formulario.append('arquivo', arquivo, nome);
  try {
    const { ok, status, dados } = await chamar(`/importacoes?tipo=${tipo}`, { method: 'POST', body: formulario });
    if (ok && status === 202) return desfechoDoEnvio(nome, `recebido, na fila (importação nº ${dados.id}).`, false);
    if (ok) return desfechoDoEnvio(nome, `já enviado antes (importação nº ${dados.id}).`, false);
    return desfechoDoEnvio(nome, textosDoProblema(dados, status).join(' '), true);
  } catch (erro) {
    return desfechoDoEnvio(nome, erro.message, true);
  }
}

function enviando(sim) {
  for (const botao of [$('botao-enviar'), $('botao-exemplos')]) botao.disabled = sim;
}

async function enviar(arquivos) {
  enviando(true);
  mostrarMensagem('Enviando…');
  const desfechos = await Promise.all(arquivos.map((a) => enviarArquivo(a.tipo, a.arquivo, a.nome)));
  substituir($('desfecho-envio'), ...desfechos);
  enviando(false);
  const falhas = desfechos.filter((d) => d.classList.contains('com-erro')).length;
  if (falhas === 0) mostrarMensagem('Envio concluído.');
  else if (falhas === desfechos.length) mostrarMensagem('Nenhum arquivo foi aceito: veja o motivo abaixo.', true);
  else mostrarMensagem('Um dos arquivos não foi aceito: veja o motivo abaixo.', true);
  await atualizarListas();
}

function aoEnviar(evento) {
  evento.preventDefault();
  const escolhidos = [
    { tipo: 'vendas', campo: $('arquivo-vendas') },
    { tipo: 'recebiveis', campo: $('arquivo-recebiveis') },
  ]
    .filter((e) => e.campo.files.length > 0)
    .map((e) => ({ tipo: e.tipo, arquivo: e.campo.files[0], nome: e.campo.files[0].name }));
  if (escolhidos.length === 0) {
    mostrarMensagem('Escolha pelo menos um arquivo para enviar.', true);
    return;
  }
  return enviar(escolhidos);
}

async function aoEnviarExemplos() {
  enviando(true);
  try {
    const exemplos = await Promise.all(
      [
        { tipo: 'vendas', nome: 'vendas.csv' },
        { tipo: 'recebiveis', nome: 'recebiveis.csv' },
      ].map(async (e) => {
        const resposta = await fetch(`/exemplos/${e.nome}`);
        if (!resposta.ok) throw new Error('Os exemplos não estão disponíveis nesta API.');
        return { ...e, arquivo: await resposta.blob() };
      }),
    );
    await enviar(exemplos);
  } catch (erro) {
    enviando(false);
    mostrarMensagem(erro instanceof TypeError ? ERRO_DE_REDE : erro.message, true);
  }
}

// ---------- Importações ----------

function linhaDeImportacao(i) {
  const contagens = i.contagens;
  const numero = (valor) => celula(contagens ? inteiro.format(valor) : '—', 'num');
  return criar(
    'tr',
    {},
    celula(i.id, 'num'),
    celula(TIPOS_DE_ARQUIVO[i.tipo] ?? i.tipo),
    celula(i.nomeOriginal ?? '—', 'quebra'),
    celula(i.situacao === 'falhou' && i.erro ? `Falhou: ${i.erro}` : (SITUACOES[i.situacao] ?? i.situacao), `situacao-${i.situacao}`),
    numero(contagens?.lidas),
    numero(contagens?.novas),
    numero(contagens?.atualizadas),
    numero(contagens?.semMudanca),
  );
}

function errosDeLeitura(i) {
  const detalhes = criar('details');
  detalhes.open = importacoesAbertas.has(i.id);
  detalhes.addEventListener('toggle', () => {
    if (detalhes.open) importacoesAbertas.add(i.id);
    else importacoesAbertas.delete(i.id);
  });
  const resumo = criar('summary', { texto: `Importação nº ${i.id} (${i.nomeOriginal ?? 'sem nome'}): ${contar(i.totalErros, 'erro', 'erros')} de leitura` });
  const linhas = i.erros.map((e) => criar('tr', {}, celula(e.linha, 'num'), celula(e.coluna ?? '—'), celula(e.mensagem, 'quebra')));
  const tabela = criar(
    'table',
    {},
    criar('caption', { texto: `Erros de leitura da importação nº ${i.id}` }),
    criar(
      'thead',
      {},
      criar('tr', {}, criar('th', { texto: 'Linha', classe: 'num', atributos: { scope: 'col' } }), criar('th', { texto: 'Coluna', atributos: { scope: 'col' } }), criar('th', { texto: 'Mensagem', atributos: { scope: 'col' } })),
    ),
    criar('tbody', {}, ...linhas),
  );
  detalhes.append(resumo, criar('div', { classe: 'rolagem' }, tabela));
  const faltam = i.totalErros - i.erros.length;
  if (faltam > 0) detalhes.append(criar('p', { classe: 'nota', texto: `e mais ${contar(faltam, 'erro', 'erros')}.` }));
  return detalhes;
}

function mostrarImportacoes() {
  substituir($('corpo-importacoes'), ...importacoes.map(linhaDeImportacao));
  $('vazio-importacoes').hidden = importacoes.length > 0;
  substituir($('erros-importacoes'), ...importacoes.filter((i) => i.totalErros > 0).map(errosDeLeitura));
}

// ---------- Conciliações ----------

function linhaDeConciliacao(c) {
  const botao = criar('button', { texto: 'Ver resultado', classe: 'secundario', atributos: { type: 'button', 'aria-label': `Ver resultado da conciliação nº ${c.id}` } });
  botao.addEventListener('click', () => escolher(c.id));
  const situacao = c.situacao === 'falhou' && c.erro ? `Falhou: ${c.erro}` : (SITUACOES[c.situacao] ?? c.situacao);
  return criar('tr', {}, celula(c.id, 'num'), celula(`${formatarData(c.de)} a ${formatarData(c.ate)}`), celula(situacao, `situacao-${c.situacao}`), criar('td', {}, botao));
}

function mostrarConciliacoes() {
  substituir($('corpo-conciliacoes'), ...conciliacoes.map(linhaDeConciliacao));
  $('vazio-conciliacoes').hidden = conciliacoes.length > 0;
}

async function aoConciliar(evento) {
  evento.preventDefault();
  const erro = $('erro-conciliacao');
  erro.textContent = '';
  const botao = $('botao-conciliar');
  botao.disabled = true;
  try {
    const corpo = JSON.stringify({ de: $('campo-de').value, ate: $('campo-ate').value });
    const { ok, dados, status } = await chamar('/conciliacoes', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: corpo });
    if (!ok) {
      erro.textContent = textosDoProblema(dados, status).join(' ');
      return;
    }
    mostrarMensagem(`Conciliação nº ${dados.id} pedida.`);
    conciliacaoEscolhida = dados.id;
    await atualizarListas();
  } catch (e) {
    erro.textContent = e.message;
  } finally {
    botao.disabled = false;
  }
}

function escolher(id) {
  conciliacaoEscolhida = id;
  estado.chaveDoResultado = '';
  mostrarResultado();
}

// ---------- Resultado ----------

function cartao(titulo, linhas, classe = 'cartao') {
  const lista = criar('dl');
  for (const [nome, valor] of linhas) lista.append(criar('div', {}, criar('dt', { texto: nome }), criar('dd', { texto: valor })));
  return criar('div', { classe }, criar('h3', { texto: titulo }), lista);
}

function mostrarCartoes(resumo) {
  const porTipo = resumo.divergencias.map((d) => [rotuloDoTipo(d.tipo), `${inteiro.format(d.quantidade)} · ${moeda.format(d.valor)}`]);
  substituir(
    $('cartoes'),
    cartao('Vendas no cartão', [['Quantidade', inteiro.format(resumo.vendas.quantidade)], ['Valor', moeda.format(resumo.vendas.valor)]]),
    cartao('Transações', [
      ['Quantidade', inteiro.format(resumo.transacoes.quantidade)],
      ['Bruto', moeda.format(resumo.transacoes.bruto)],
      ['Taxa', moeda.format(resumo.transacoes.taxa)],
      ['Líquido', moeda.format(resumo.transacoes.liquido)],
    ]),
    cartao('Pares formados', [['Pelo NSU', inteiro.format(resumo.paresPeloNsu)], ['Pelos atributos', inteiro.format(resumo.paresPelosAtributos)]]),
    cartao('Sem condição no contrato', [['Transações', inteiro.format(resumo.transacoesSemCondicao)]]),
    cartao('Divergências por tipo', porTipo, 'cartao largo'),
  );
}

function preencherFiltro() {
  const filtro = $('filtro-tipo');
  const opcoes = [criar('option', { texto: 'Todos', atributos: { value: '' } })];
  for (const [valor, rotulo] of Object.entries(TIPOS_DE_DIVERGENCIA)) opcoes.push(criar('option', { texto: rotulo, atributos: { value: valor } }));
  substituir(filtro, ...opcoes);
}

/** Decide o que a área do resultado mostra e só busca as divergências quando a conciliação escolhida muda de situação. */
function mostrarResultado() {
  const conciliacao = conciliacoes.find((c) => c.id === conciliacaoEscolhida);
  const aviso = $('estado-resultado');
  const resultado = $('resultado');
  if (!conciliacao) {
    resultado.hidden = true;
    aviso.hidden = false;
    aviso.textContent = 'Peça uma conciliação ou escolha uma na lista.';
    return;
  }
  const chave = `${conciliacao.id}:${conciliacao.situacao}`;
  if (chave === estado.chaveDoResultado) return;
  estado.chaveDoResultado = chave;
  aviso.hidden = false;
  if (conciliacao.situacao === 'pendente') {
    resultado.hidden = true;
    aviso.textContent = `Conciliação nº ${conciliacao.id}: na fila…`;
    return;
  }
  if (conciliacao.situacao === 'falhou' || !conciliacao.resumo) {
    resultado.hidden = true;
    aviso.textContent = `Conciliação nº ${conciliacao.id} falhou: ${conciliacao.erro ?? 'erro desconhecido.'}`;
    return;
  }
  aviso.hidden = true;
  resultado.hidden = false;
  $('legenda-divergencias').textContent = `Divergências da conciliação nº ${conciliacao.id} (${formatarData(conciliacao.de)} a ${formatarData(conciliacao.ate)})`;
  mostrarCartoes(conciliacao.resumo);
  estado.tipo = '';
  estado.pagina = 1;
  estado.totalDePaginas = 1;
  $('filtro-tipo').value = '';
  carregarDivergencias();
}

async function carregarDivergencias() {
  const id = conciliacaoEscolhida;
  const pedido = ++estado.pedido;
  const parametros = new URLSearchParams({ pagina: String(estado.pagina), tamanho: String(TAMANHO_DA_PAGINA) });
  if (estado.tipo) parametros.set('tipo', estado.tipo);
  const csv = $('baixar-csv');
  csv.href = `/conciliacoes/${id}/divergencias.csv${estado.tipo ? `?tipo=${encodeURIComponent(estado.tipo)}` : ''}`;
  try {
    const { ok, dados, status } = await chamar(`/conciliacoes/${id}/divergencias?${parametros}`);
    if (pedido !== estado.pedido) return; // uma resposta antiga, de um filtro ou página que já mudou
    if (!ok) {
      mostrarMensagem(textosDoProblema(dados, status).join(' '), true);
      return;
    }
    mostrarDivergencias(dados);
  } catch (erro) {
    if (pedido === estado.pedido) mostrarMensagem(erro.message, true);
  }
}

function linhaDeDivergencia(d) {
  return criar(
    'tr',
    {},
    celula(formatarData(d.data)),
    celula(rotuloDoTipo(d.tipo)),
    celula(d.idVenda ?? '—', 'quebra'),
    celula(d.nsus.length > 0 ? d.nsus.join(', ') : '—'),
    celula(moeda.format(d.valor), 'num'),
    celula(d.descricao, 'quebra'),
  );
}

function mostrarDivergencias(pagina) {
  substituir($('corpo-divergencias'), ...pagina.itens.map(linhaDeDivergencia));
  $('vazio-divergencias').hidden = pagina.total > 0;
  $('texto-pagina').textContent =
    pagina.total === 0
      ? '0 divergências'
      : `Página ${inteiro.format(pagina.pagina)} de ${inteiro.format(pagina.totalDePaginas)} · ${contar(pagina.total, 'divergência', 'divergências')}`;
  estado.totalDePaginas = Math.max(1, pagina.totalDePaginas);
  $('botao-anterior').disabled = pagina.pagina <= 1;
  $('botao-proxima').disabled = pagina.pagina >= pagina.totalDePaginas;
}

function aoMudarFiltro() {
  estado.tipo = $('filtro-tipo').value;
  estado.pagina = 1;
  estado.totalDePaginas = 1;
  carregarDivergencias();
}

/** Cliques rápidos não passam da primeira nem da última página conhecida. */
function irParaPagina(delta) {
  const nova = Math.min(Math.max(1, estado.pagina + delta), estado.totalDePaginas);
  if (nova === estado.pagina) return;
  estado.pagina = nova;
  carregarDivergencias();
}

// ---------- Contrato ----------

async function carregarContrato() {
  try {
    const { ok, dados } = await chamar('/contrato');
    if (!ok) return;
    substituir(
      $('corpo-contrato'),
      ...dados.condicoes.map((c) =>
        criar('tr', {}, celula(c.bandeira), celula(FAIXAS[c.faixa] ?? c.faixa), celula(`${percentual.format(c.taxa)}%`, 'num'), celula(inteiro.format(c.prazoDias), 'num')),
      ),
    );
  } catch (erro) {
    mostrarMensagem(erro.message, true);
  }
}

// ---------- Início ----------

preencherFiltro();
$('form-envio').addEventListener('submit', aoEnviar);
$('botao-exemplos').addEventListener('click', aoEnviarExemplos);
$('form-conciliacao').addEventListener('submit', aoConciliar);
$('filtro-tipo').addEventListener('change', aoMudarFiltro);
$('botao-anterior').addEventListener('click', () => irParaPagina(-1));
$('botao-proxima').addEventListener('click', () => irParaPagina(1));
carregarContrato();
atualizarListas();

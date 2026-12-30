'use strict';

const $ = (sel) => document.querySelector(sel);
const $$ = (sel) => Array.from(document.querySelectorAll(sel));

// ---- Tabs ---------------------------------------------------------------

// One implementation for every tab list: click or arrow keys, aria-selected drives the look.
function wireTabs(list, onSelect) {
  const tabs = Array.from(list.querySelectorAll('[role="tab"]'));
  const select = (tab, focus) => {
    for (const t of tabs) {
      const on = t === tab;
      t.setAttribute('aria-selected', String(on));
      t.tabIndex = on ? 0 : -1;
      document.getElementById(t.getAttribute('aria-controls')).hidden = !on;
    }
    if (focus) tab.focus();
    if (onSelect) onSelect(tab);
  };
  tabs.forEach((tab, i) => {
    tab.addEventListener('click', () => select(tab));
    tab.addEventListener('keydown', (ev) => {
      const step = { ArrowRight: 1, ArrowLeft: -1 }[ev.key];
      if (!step) return;
      ev.preventDefault();
      select(tabs[(i + step + tabs.length) % tabs.length], true);
    });
  });
}
$$('.tabs').forEach((list) => wireTabs(list, () => hidePopover()));

const icon = (name, cls = '') =>
  `<svg class="icon ${cls}" aria-hidden="true"><use href="/static/icons.svg#${name}"></use></svg>`;
const plural = (n, one, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;

function showStage(panelId, stageId) {
  $$(`#${panelId} .stage`).forEach((s) => s.classList.toggle('active', s.id === stageId));
}

// ---- Client-side validation --------------------------------------------

function luhnValid(digits) {
  if (!/^\d+$/.test(digits) || digits.length === 0) return false;
  let total = 0;
  const parity = digits.length % 2;
  for (let i = 0; i < digits.length; i++) {
    let n = parseInt(digits[i], 10);
    if (i % 2 === parity) {
      n *= 2;
      if (n > 9) n -= 9;
    }
    total += n;
  }
  return total % 10 === 0;
}

function validatePersonnummer(text) {
  const digits = text.replace(/[-+]/g, '');
  if (digits.length !== 10 && digits.length !== 12) return { ok: false, message: 'a personnummer has 10 or 12 digits' };
  const ten = digits.length === 12 ? digits.slice(2) : digits;
  if (!/^\d{10}$/.test(ten)) return { ok: false, message: 'a personnummer has only digits' };
  return luhnValid(ten)
    ? { ok: true }
    : { ok: false, message: 'the check digit is wrong, so it will not look like a real number' };
}

function validateOrgnr(text) {
  const digits = text.replace(/[^\d]/g, '');
  if (digits.length !== 10) return { ok: false, message: 'an organisationsnummer has 10 digits' };
  if (parseInt(digits[2], 10) < 2) return { ok: false, message: 'the third digit of an organisationsnummer is 2 or higher' };
  return luhnValid(digits)
    ? { ok: true }
    : { ok: false, message: 'the check digit is wrong, so it will not look like a real number' };
}

function validateBankgiro(text) {
  const digits = text.replace(/[^\d]/g, '');
  if (digits.length < 7 || digits.length > 8) return { ok: false, message: 'this kind of number has 7 or 8 digits' };
  return luhnValid(digits)
    ? { ok: true }
    : { ok: false, message: 'the check digit is wrong, so it will not look like a real number' };
}

function validateIban(text) {
  const compact = text.replace(/\s+/g, '').toUpperCase();
  if (!/^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$/.test(compact)) return { ok: false, message: 'this does not look like an IBAN' };
  return { ok: true };
}

function validateCreditCard(text) {
  const digits = text.replace(/[^\d]/g, '');
  if (digits.length < 13 || digits.length > 19) return { ok: false, message: 'a card number has 13 to 19 digits' };
  return luhnValid(digits) ? { ok: true } : { ok: false, message: 'the check digit is wrong, so it will not look like a real number' };
}

function validateEmail(text) {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(text)
    ? { ok: true }
    : { ok: false, message: 'this does not look like an email address' };
}

function validateForType(type, value) {
  if (!value || !value.trim()) return { ok: false, message: 'the replacement is empty' };
  switch (type) {
    case 'PERSONNUMMER': return validatePersonnummer(value);
    case 'ORGNR':        return validateOrgnr(value);
    case 'BANKGIRO':
    case 'PLUSGIRO':     return validateBankgiro(value);
    case 'IBAN':         return validateIban(value);
    case 'CREDIT_CARD':  return validateCreditCard(value);
    case 'EMAIL':        return validateEmail(value);
    default:             return { ok: true };
  }
}

// ---- Clean flow ---------------------------------------------------------

// Types a user can pick when adding a term.
const TYPE_OPTIONS = [
  'PERSON', 'COMPANY', 'CITY', 'STREET', 'EMAIL', 'PHONE',
  'PERSONNUMMER', 'ORGNR', 'ID_NUMBER', 'CASE_NUMBER', 'DATE', 'CUSTOM',
];

const TYPE_LABELS = {
  PERSON: 'Person',
  COMPANY: 'Company',
  CITY: 'Place',
  LOCATION: 'Place',
  STREET: 'Address',
  ADDRESS: 'Address',
  POSTAL_CODE: 'Postal code',
  EMAIL: 'Email',
  PHONE: 'Phone',
  URL: 'Web address',
  IP: 'IP address',
  PERSONNUMMER: 'Personnummer',
  ORGNR: 'Organisationsnummer',
  VAT: 'VAT number',
  BANKGIRO: 'Bankgiro',
  PLUSGIRO: 'Plusgiro',
  IBAN: 'IBAN',
  CREDIT_CARD: 'Bank card',
  BANK_ACCOUNT: 'Bank account',
  SECRET: 'Password or key',
  PASSPORT: 'Passport',
  LICENSE_PLATE: 'Licence plate',
  ID_NUMBER: 'ID or account number',
  CASE_NUMBER: 'Case number',
  DATE: 'Date',
  AGE: 'Age',
  CUSTOM: 'Other',
};

/** Plain-language name of a type. A type without a label shows as words: TAX_ID → "Tax id". */
function typeLabel(type) {
  if (TYPE_LABELS[type]) return TYPE_LABELS[type];
  const words = String(type || 'Other').replace(/_/g, ' ').toLowerCase();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

const typeBadge = (type) => `<span class="badge">${escapeHtml(typeLabel(type))}</span>`;

function typeOptionsHtml(selected) {
  const sel = TYPE_OPTIONS.includes(selected) ? selected : 'CUSTOM';
  return TYPE_OPTIONS.map((v) =>
    `<option value="${v}"${v === sel ? ' selected' : ''}>${escapeHtml(typeLabel(v))}</option>`).join('');
}

const cleanState = {
  sessionId: null,
  entities: [],
  candidates: [],
  document: [],
  excluded: new Set(),
  customFakes: new Map(), // entity_id → user-chosen fake (string)
  currentFakes: new Map(), // entity_id → current fake (auto or custom), used for duplicate detection
  sort: { key: null, dir: 1 },          // key: type | original | fake | count; null = document order
  filter: { text: '', type: '', status: '' },
};

function wireDropzone(zone, input, onFile) {
  zone.addEventListener('click', () => input.click());
  input.addEventListener('change', (e) => {
    if (e.target.files[0]) onFile(e.target.files[0]);
  });
  ['dragenter', 'dragover'].forEach((evt) =>
    zone.addEventListener(evt, (e) => { e.preventDefault(); zone.classList.add('dragover'); })
  );
  ['dragleave', 'drop'].forEach((evt) =>
    zone.addEventListener(evt, (e) => { e.preventDefault(); zone.classList.remove('dragover'); })
  );
  zone.addEventListener('drop', (e) => {
    e.preventDefault();
    if (e.dataTransfer.files[0]) onFile(e.dataTransfer.files[0]);
  });
}

wireDropzone($('#dropzone-clean'), $('#file-clean'), uploadClean);
$('#add-term-type').innerHTML = typeOptionsHtml('PERSON');

async function uploadClean(file) {
  $('#clean-processing-text').textContent = 'Looking for sensitive details…';
  showStage('panel-clean', 'clean-processing');
  try {
    const body = new FormData();
    body.append('file', file);
    const res = await fetch('/api/clean/upload', { method: 'POST', body });
    if (!res.ok) throw await responseError(res);
    const data = await res.json();
    cleanState.sessionId = data.session_id;
    cleanState.excluded = new Set();
    cleanState.customFakes = new Map();
    applyPreviewState(data);
    $('#clean-filename').textContent = data.filename || file.name;
    $('#add-term-msg').hidden = true;
    showStage('panel-clean', 'clean-preview');
  } catch (err) {
    showCleanError(err);
  }
}

/** Take a server preview state ({entities, candidates, document}) and re-render everything. */
function applyPreviewState(data) {
  cleanState.entities = data.entities;
  cleanState.candidates = data.candidates || [];
  cleanState.document = data.document || [];
  const ids = new Set(data.entities.map((e) => e.id));
  cleanState.excluded = new Set([...cleanState.excluded].filter((id) => ids.has(id)));
  cleanState.currentFakes = new Map(data.entities.map((e) => [e.id, e.fake]));
  renderEntities();
  renderDocument();
  renderAmbiguous();
}

/** The server's error as a message people can act on. */
async function responseError(res) {
  let msg = await res.text();
  try { msg = JSON.parse(msg).detail || msg; } catch (_) { /* plain text */ }
  if (msg === 'Unknown session') msg = 'This document was removed from memory after a few minutes without use. Start over and upload it again.';
  if (msg.startsWith('Invalid mapping file')) msg = 'The mapping file could not be read. Choose the file ending in _MAPPING.json that you saved when you cleaned the document.';
  return new Error(msg || 'The server did not answer as expected. Try again.');
}

async function postForm(url, fields) {
  const body = new FormData();
  for (const [k, v] of Object.entries(fields)) body.append(k, v);
  const res = await fetch(url, { method: 'POST', body });
  if (!res.ok) throw await responseError(res);
  return res.json();
}

async function addTerm(term, type) {
  const data = await postForm('/api/clean/add-term', { session_id: cleanState.sessionId, term, type });
  applyPreviewState(data);
  return data.added;
}

async function setFake(entityId, fake) {
  const data = await postForm('/api/clean/set-fake', { session_id: cleanState.sessionId, entity_id: entityId, fake });
  applyPreviewState(data);
}

function setExcluded(id, excluded) {
  if (excluded) cleanState.excluded.add(id); else cleanState.excluded.delete(id);
  const cb = $(`#entity-body input[data-id="${id}"]`);
  if (cb) {
    cb.checked = !excluded;
    cb.closest('tr').classList.toggle('kept', excluded);
  }
  renderReviewSummary();
  renderDocument();
}

/** What will happen, next to the button that does it. */
function renderReviewSummary() {
  const kept = cleanState.excluded.size;
  $('#review-summary').textContent = [
    `${cleanState.entities.length - kept} will be replaced`,
    kept ? `${kept} kept as is` : '',
    cleanState.candidates.length ? `${cleanState.candidates.length} possibly sensitive, not replaced` : '',
  ].filter(Boolean).join(', ') + '.';
  const shown = cleanState.entities.filter(matchesFilter);
  const on = shown.filter((e) => !cleanState.excluded.has(e.id)).length;
  $('#select-all').checked = shown.length > 0 && on === shown.length;
  $('#select-all').indeterminate = on > 0 && on < shown.length;
  $('#select-all').disabled = shown.length === 0;
}

// ---- Table view

/** Position of each entity's first occurrence in the document, for the default order. */
function documentOrder() {
  const order = new Map();
  let n = 0;
  for (const para of cleanState.document) {
    for (const span of [...para.spans].sort((a, b) => a.start - b.start)) {
      if (!order.has(span.entity_id)) order.set(span.entity_id, n++);
    }
  }
  return order;
}

function entityStatus(e) {
  return {
    replaced: !cleanState.excluded.has(e.id),
    kept: cleanState.excluded.has(e.id),
    uncertain: !!e.uncertain,
    manual: (e.sources || []).includes('manual'),
    edited: cleanState.customFakes.has(e.id),
  };
}

function matchesFilter(e) {
  const { text, type, status } = cleanState.filter;
  if (type && e.type !== type) return false;
  if (status && !entityStatus(e)[status]) return false;
  if (text) {
    const q = text.toLowerCase();
    const hay = [e.original, e.fake, typeLabel(e.type), ...(e.aliases || [])].join(' ').toLowerCase();
    if (!hay.includes(q)) return false;
  }
  return true;
}

const collator = new Intl.Collator('sv', { sensitivity: 'base', numeric: true });

function sortedEntities(list) {
  const order = documentOrder();
  const byDoc = (a, b) => (order.get(a.id) ?? 1e9) - (order.get(b.id) ?? 1e9);
  const { key, dir } = cleanState.sort;
  if (!key) return [...list].sort(byDoc);
  const value = {
    type: (e) => typeLabel(e.type),
    original: (e) => e.original,
    fake: (e) => e.fake,
    count: (e) => e.occurrences,
  }[key];
  return [...list].sort((a, b) => {
    const va = value(a), vb = value(b);
    const c = typeof va === 'number' ? va - vb : collator.compare(va, vb);
    return c * dir || byDoc(a, b);
  });
}

/** Rebuild the type filter options from the entities present (with counts). */
function renderTypeFilter() {
  const sel = $('#filter-type');
  const counts = new Map();
  for (const e of cleanState.entities) counts.set(e.type, (counts.get(e.type) || 0) + 1);
  const current = cleanState.filter.type;
  if (current && !counts.has(current)) cleanState.filter.type = '';
  sel.innerHTML = `<option value="">All types (${cleanState.entities.length})</option>` +
    [...counts.keys()].sort((a, b) => collator.compare(typeLabel(a), typeLabel(b))).map((t) =>
      `<option value="${escapeHtml(t)}"${t === cleanState.filter.type ? ' selected' : ''}>${escapeHtml(typeLabel(t))} (${counts.get(t)})</option>`).join('');
}

function visibleEntities() {
  return sortedEntities(cleanState.entities.filter(matchesFilter));
}

function renderEntities() {
  const body = $('#entity-body');
  body.innerHTML = '';
  renderTypeFilter();
  const rows = visibleEntities();
  const filtered = !!(cleanState.filter.text || cleanState.filter.type || cleanState.filter.status);
  $('#filter-summary').textContent = filtered ? `Showing ${rows.length} of ${cleanState.entities.length}.` : '';
  $('#filter-clear').hidden = !filtered;
  $('#table-empty').hidden = rows.length > 0;
  $('#table-empty').textContent = filtered ? 'Nothing matches the filters.' : 'No sensitive details were found. Add a term if something was missed.';
  $$('#entity-table th[data-sort]').forEach((th) => {
    const dir = th.dataset.sort === cleanState.sort.key ? cleanState.sort.dir : 0;
    th.setAttribute('aria-sort', { 1: 'ascending', [-1]: 'descending', 0: 'none' }[dir]);
    th.querySelector('.icon')?.remove();
    th.querySelector('.sort').insertAdjacentHTML('beforeend', icon({ 1: 'arrow-up', [-1]: 'arrow-down', 0: 'chevrons-up-down' }[dir]));
  });
  for (const e of rows) {
    const tr = document.createElement('tr');
    tr.dataset.id = e.id;
    tr.dataset.type = e.type;
    const excluded = cleanState.excluded.has(e.id);
    if (excluded) tr.classList.add('kept');
    const flags = [
      e.uncertain ? `<span class="badge attention" title="The detection was ${Math.round(e.confidence * 100)}% sure">Uncertain</span>` : '',
      (e.sources || []).includes('manual') ? '<span class="badge added">Added by you</span>' : '',
    ].join('');
    const edited = cleanState.customFakes.has(e.id) ? '<span class="cell-flags"><span class="badge added">Edited by you</span></span>' : '';
    const variants = e.aliases.length
      ? ` <span class="hint" title="${escapeHtml(e.aliases.join(', '))}">and ${plural(e.aliases.length, 'variant')}</span>` : '';
    tr.innerHTML = `
      <td class="col-check"><input type="checkbox" data-id="${e.id}" aria-label="Replace ${escapeHtml(e.original)}" ${excluded ? '' : 'checked'} /></td>
      <td>${escapeHtml(e.original)}${variants}${flags ? ` <span class="cell-flags">${flags}</span>` : ''}</td>
      <td class="col-fake">
        <button type="button" class="fake-display" title="Change replacement"><span class="fake-text">${escapeHtml(e.fake)}</span>${icon('pencil')}</button>${edited}
        <p class="status-note attention fake-warning" hidden></p>
      </td>
      <td class="col-type">${typeBadge(e.type)}</td>
      <td class="col-count">${e.occurrences}</td>
    `;
    body.appendChild(tr);
  }
  body.querySelectorAll('input[type="checkbox"]').forEach((cb) => {
    cb.addEventListener('change', (ev) => setExcluded(ev.currentTarget.dataset.id, !ev.currentTarget.checked));
  });
  body.querySelectorAll('.fake-display').forEach((el) => {
    el.addEventListener('click', (e) => beginEdit(e.currentTarget.closest('tr')));
  });
  renderReviewSummary();
}

// Sorting: click a header → ascending, again → descending, third time → document order.
$$('#entity-table th[data-sort]').forEach((th) => {
  th.querySelector('.sort').addEventListener('click', () => {
    const key = th.dataset.sort;
    const s = cleanState.sort;
    if (s.key !== key) { s.key = key; s.dir = 1; }
    else if (s.dir === 1) s.dir = -1;
    else { s.key = null; s.dir = 1; }
    renderEntities();
  });
});

// Filtering
let filterTimer = null;
$('#filter-text').addEventListener('input', (ev) => {
  clearTimeout(filterTimer);
  filterTimer = setTimeout(() => { cleanState.filter.text = ev.target.value.trim(); renderEntities(); }, 120);
});
$('#filter-type').addEventListener('change', (ev) => { cleanState.filter.type = ev.target.value; renderEntities(); });
$('#filter-status').addEventListener('change', (ev) => { cleanState.filter.status = ev.target.value; renderEntities(); });
$('#filter-clear').addEventListener('click', () => {
  cleanState.filter = { text: '', type: '', status: '' };
  $('#filter-text').value = '';
  $('#filter-status').value = '';
  renderEntities();
});

/** Soft checks for a new fake; returns a warning message or ''. */
function fakeWarning(id, type, newVal) {
  for (const [otherId, otherFake] of cleanState.currentFakes) {
    if (otherId !== id && otherFake === newVal) {
      const other = cleanState.entities.find((e) => e.id === otherId);
      return `“${other ? other.original : 'another entry'}” already has this replacement, so the two cannot be told apart later`;
    }
  }
  const v = validateForType(type, newVal);
  return v.ok ? '' : v.message;
}

/** Validate and apply a new fake for an entity. Returns '' or a warning to show. */
async function commitFake(id, newVal) {
  const entry = cleanState.entities.find((e) => e.id === id);
  newVal = newVal.trim();
  if (!entry || !newVal || newVal === entry.fake) return '';
  if (newVal === entry.original) return 'that is the original text, so the replacement was not changed';
  const warning = fakeWarning(id, entry.type, newVal);
  cleanState.customFakes.set(id, newVal);
  await setFake(id, newVal);
  return warning;
}

function beginEdit(tr) {
  if (!tr) return;
  if (tr.querySelector('.fake-input')) return; // already editing
  const cell = tr.querySelector('.col-fake');
  const display = cell.querySelector('.fake-display');
  const warn = cell.querySelector('.fake-warning');
  const id = tr.dataset.id;

  const input = document.createElement('input');
  input.type = 'text';
  input.className = 'input fake-input';
  input.setAttribute('aria-label', 'Replacement');
  input.value = display.textContent;
  input.setAttribute('spellcheck', 'false');
  input.setAttribute('autocomplete', 'off');

  display.hidden = true;
  warn.hidden = true;
  cell.insertBefore(input, warn);
  input.focus();
  input.select();

  let done = false;
  const commit = async () => {
    if (done) return;
    done = true;
    try {
      const warning = await commitFake(id, input.value);
      if (warning) {
        const w = $(`#entity-body tr[data-id="${id}"] .fake-warning`);
        if (w) showWarn(w, warning);
      }
    } catch (err) {
      showWarn(warn, err.message);
    }
    input.remove();
    display.hidden = false;
  };
  const cancel = () => {
    done = true;
    input.remove();
    display.hidden = false;
  };
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') { e.preventDefault(); commit(); }
    else if (e.key === 'Escape') { e.preventDefault(); cancel(); }
  });
  input.addEventListener('blur', commit);
}

function showWarn(el, message) {
  el.textContent = message.charAt(0).toUpperCase() + message.slice(1) + (/[.!?]$/.test(message) ? '' : '.');
  el.hidden = false;
}

// The header checkbox acts on the rows currently shown (all rows when unfiltered).
$('#select-all').addEventListener('change', (ev) => {
  for (const e of cleanState.entities.filter(matchesFilter)) {
    if (ev.target.checked) cleanState.excluded.delete(e.id); else cleanState.excluded.add(e.id);
  }
  renderEntities();
  renderDocument();
});

// ---- Document view

$('#show-originals').addEventListener('change', renderDocument);

function renderDocument() {
  const view = $('#doc-view');
  const showOriginals = $('#show-originals').checked;
  $('#doc-label').textContent = showOriginals ? 'Original text' : 'Preview of the cleaned document';
  const entityById = new Map(cleanState.entities.map((e) => [e.id, e]));
  const parts = [];
  let blankRun = 0;
  cleanState.document.forEach((para, pi) => {
    if (!para.text.trim()) {
      if (++blankRun === 1 && parts.length) parts.push('<p class="doc-para blank"></p>');
      return;
    }
    blankRun = 0;
    const marks = [
      ...para.spans.map((s, si) => ({ ...s, kind: 'sub', si })),
      ...para.candidates.map((c, ci) => ({ ...c, kind: 'cand', ci })),
    ].sort((a, b) => a.start - b.start);
    let html = '';
    let pos = 0;
    for (const m of marks) {
      if (m.start < pos) continue; // never nest
      html += escapeHtml(para.text.slice(pos, m.start));
      const original = para.text.slice(m.start, m.end);
      if (m.kind === 'sub') {
        const e = entityById.get(m.entity_id);
        const excluded = cleanState.excluded.has(m.entity_id);
        const shown = excluded || showOriginals ? original : m.fake;
        const cls = ['sub', excluded ? 'excluded' : '', e && e.uncertain ? 'uncertain' : ''].join(' ');
        const tip = excluded ? `${e ? typeLabel(e.type) : ''}, kept as is` : `“${original}” becomes “${m.fake}”`;
        html += `<mark class="${cls}" tabindex="0" role="button" data-eid="${m.entity_id}" data-pi="${pi}" data-si="${m.si}" title="${escapeHtml(tip)}">${escapeHtml(shown)}</mark>`;
      } else {
        html += `<span class="cand" tabindex="0" role="button" data-pi="${pi}" data-ci="${m.ci}" title="High risk: possibly sensitive, not replaced. Click to replace.">${escapeHtml(original)}</span>`;
      }
      pos = m.end;
    }
    html += escapeHtml(para.text.slice(pos));
    parts.push(`<p class="doc-para">${html}</p>`);
  });
  view.innerHTML = parts.join('') || '<p class="hint">The document is empty.</p>';
}

$('#doc-view').addEventListener('click', (ev) => {
  const mark = ev.target.closest('mark.sub');
  if (mark) {
    ev.stopPropagation();
    openEntityPopover(mark);
    return;
  }
  const cand = ev.target.closest('.cand');
  if (cand) {
    ev.stopPropagation();
    const para = cleanState.document[+cand.dataset.pi];
    const c = para.candidates[+cand.dataset.ci];
    const info = cleanState.candidates.find((x) => x.type === c.type && x.value.toLowerCase() === c.value.toLowerCase());
    openAddPopover(cand, c.value, c.type, info ? info.reason : '');
  }
});

$('#doc-view').addEventListener('keydown', (ev) => {
  if ((ev.key === 'Enter' || ev.key === ' ') && ev.target.matches('mark.sub, .cand')) {
    ev.preventDefault();
    ev.target.click();
  }
});

$('#doc-view').addEventListener('mouseup', () => {
  const sel = window.getSelection();
  if (!sel || sel.isCollapsed) return;
  const text = sel.toString().replace(/\s+/g, ' ').trim();
  if (text.length < 2 || text.length > 120) return;
  if (!$('#doc-view').contains(sel.anchorNode)) return;
  const rect = sel.getRangeAt(0).getBoundingClientRect();
  openAddPopover(rect, text, guessType(text), '');
});

function guessType(text) {
  if (/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(text)) return 'EMAIL';
  if (/^\+?[\d\s\-()]{7,}$/.test(text)) return 'PHONE';
  if (/\d/.test(text)) return 'ID_NUMBER';
  if (/\b(AB|HB|KB|Ltd|Inc|GmbH)\b/.test(text)) return 'COMPANY';
  if (/^[A-ZÅÄÖ][\wåäöé-]+(\s+[A-ZÅÄÖ][\wåäöé-]+){0,2}$/.test(text)) return 'PERSON';
  return 'CUSTOM';
}

// ---- Popover

const popover = $('#popover');

function placePopover(anchor) {
  const r = anchor.getBoundingClientRect ? anchor.getBoundingClientRect() : anchor;
  popover.hidden = false;
  const pw = popover.offsetWidth;
  const left = Math.min(Math.max(8, r.left + window.scrollX), window.scrollX + document.documentElement.clientWidth - pw - 8);
  popover.style.left = `${left}px`;
  // Below the word, or above it when there is no room below.
  const above = r.bottom + 6 + popover.offsetHeight > window.innerHeight && r.top - 6 - popover.offsetHeight > 0;
  popover.style.top = `${(above ? r.top - popover.offsetHeight - 6 : r.bottom + 6) + window.scrollY}px`;
}

function hidePopover() {
  popover.hidden = true;
  popover.innerHTML = '';
}

document.addEventListener('mousedown', (ev) => {
  if (!popover.hidden && !popover.contains(ev.target) && !ev.target.closest('mark.sub, .cand')) hidePopover();
});
document.addEventListener('keydown', (ev) => { if (ev.key === 'Escape') hidePopover(); });

function openEntityPopover(mark) {
  const id = mark.dataset.eid;
  const e = cleanState.entities.find((x) => x.id === id);
  if (!e) return;
  const para = cleanState.document[+mark.dataset.pi];
  const span = para.spans[+mark.dataset.si];
  const occurrenceText = para.text.slice(span.start, span.end);
  const excluded = cleanState.excluded.has(id);
  popover.innerHTML = `
    <div class="pop-head">${typeBadge(e.type)}
      ${e.uncertain ? '<span class="badge attention">Uncertain</span>' : ''}
      <span class="hint">${plural(e.occurrences, 'mention')}</span></div>
    <dl class="field-list">
      <dt>Original</dt><dd>${escapeHtml(e.original)}</dd>
      ${occurrenceText !== e.original ? `<dt>Written here as</dt><dd>${escapeHtml(occurrenceText)}</dd><dt>Becomes here</dt><dd>${escapeHtml(span.fake)}</dd>` : ''}
    </dl>
    <label class="field"><span class="label">Replacement</span>
      <input type="text" class="input pop-fake" value="${escapeHtml(e.fake)}" spellcheck="false" autocomplete="off" /></label>
    <p class="status-note attention pop-warn" hidden></p>
    <label class="check-label"><input type="checkbox" class="pop-replace" ${excluded ? '' : 'checked'} />Replace in the cleaned document</label>
    <div class="actions">
      <button type="button" class="btn primary sm pop-save">Save</button>
      <button type="button" class="btn outline sm pop-cancel">Close</button>
    </div>`;
  placePopover(mark);
  const input = popover.querySelector('.pop-fake');
  input.focus();
  input.select();
  const save = async () => {
    const replace = popover.querySelector('.pop-replace').checked;
    try {
      const warning = await commitFake(id, input.value);
      setExcluded(id, !replace);
      if (warning) { showWarn(popover.querySelector('.pop-warn'), warning); return; }
      hidePopover();
    } catch (err) {
      showWarn(popover.querySelector('.pop-warn'), err.message);
    }
  };
  popover.querySelector('.pop-save').addEventListener('click', save);
  popover.querySelector('.pop-cancel').addEventListener('click', hidePopover);
  input.addEventListener('keydown', (ev) => { if (ev.key === 'Enter') { ev.preventDefault(); save(); } });
}

function openAddPopover(anchor, value, type, reason) {
  popover.innerHTML = `
    <dl class="field-list">
      <dt>Term</dt><dd>${escapeHtml(value)}</dd>
      ${reason ? `<dt>Not replaced because</dt><dd>${escapeHtml(reasonLabel(reason))}</dd>` : ''}
    </dl>
    <label class="field"><span class="label">Type</span><span class="select-wrap"><select class="select">${typeOptionsHtml(type)}</select>${icon('chevron-down')}</span></label>
    <p class="status-note attention pop-warn" hidden></p>
    <div class="actions">
      <button type="button" class="btn primary sm pop-add">Replace everywhere</button>
      <button type="button" class="btn outline sm pop-cancel">Close</button>
    </div>`;
  placePopover(anchor);
  popover.querySelector('.pop-add').addEventListener('click', async () => {
    const t = popover.querySelector('select').value;
    try {
      const n = await addTerm(value, t);
      if (!n) { showWarn(popover.querySelector('.pop-warn'), 'this is not a whole word in the document, or it is already replaced'); return; }
      hidePopover();
      window.getSelection().removeAllRanges();
    } catch (err) {
      showWarn(popover.querySelector('.pop-warn'), err.message);
    }
  });
  popover.querySelector('.pop-cancel').addEventListener('click', hidePopover);
}

// ---- Ambiguous list

/** Why a finding was left alone, in plain language. */
function reasonLabel(reason) {
  return {
    'low model confidence': 'the detection was unsure',
    'country (kept by default)': 'countries are kept',
    'looks like a job title': 'it looks like a job title',
    'product, platform or public agency (kept by default)': 'products, platforms and public agencies are kept',
    'filtered by rules': 'it does not look like a name or place',
    'known first name or surname': 'it may be a name, or an ordinary word',
    'could be a licence plate': 'it may be a licence plate, or a product name',
    'company name that is also an ordinary word': 'it may be a company, or an ordinary word',
  }[reason] || reason;
}

function renderAmbiguous() {
  const list = $('#ambiguous-list');
  const items = cleanState.candidates;
  $('#ambiguous-count').textContent = String(items.length);
  $('#ambiguous').hidden = items.length === 0;
  list.innerHTML = items.map((c) => {
    const why = reasonLabel(c.reason);
    return `
    <li data-cid="${c.id}">
      <span class="amb-value">${escapeHtml(c.value)}</span>
      <span class="hint">${escapeHtml(why.charAt(0).toUpperCase() + why.slice(1))}, ${plural(c.occurrences, 'mention')}</span>
      <span class="select-wrap"><select class="select" aria-label="Type of ${escapeHtml(c.value)}">${typeOptionsHtml(c.type)}</select>${icon('chevron-down')}</span>
      <button type="button" class="btn outline sm amb-add" aria-label="Replace ${escapeHtml(c.value)}">Replace</button>
    </li>`;
  }).join('');
  list.querySelectorAll('.amb-add').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const li = btn.closest('li');
      const c = cleanState.candidates.find((x) => x.id === li.dataset.cid);
      btn.disabled = true;
      try {
        await addTerm(c.value, li.querySelector('select').value);
      } catch (err) {
        btn.disabled = false;
        btn.textContent = 'Try again';
        btn.title = err.message;
      }
    });
  });
}

// ---- Add a term

function toggleAddTerm(open) {
  $('#add-term').hidden = !open;
  $('#add-term-toggle').setAttribute('aria-expanded', String(open));
  if (open) $('#add-term-input').focus();
}
$('#add-term-toggle').addEventListener('click', () => toggleAddTerm($('#add-term').hidden));

$('#add-term-form').addEventListener('submit', async (ev) => {
  ev.preventDefault();
  const input = $('#add-term-input');
  const term = input.value.trim();
  const msg = $('#add-term-msg');
  if (!term) return;
  try {
    const n = await addTerm(term, $('#add-term-type').value);
    msg.textContent = n
      ? `Replaced ${plural(n, 'mention')} of “${term}”.`
      : `“${term}” is not a whole word in the document, or it is already replaced.`;
    msg.className = n ? 'status-note added' : 'status-note attention';
    if (n) input.value = '';
  } catch (err) {
    msg.className = 'status-note attention';
    showWarn(msg, err.message);
  }
  msg.hidden = false;
});

// ---- Finalize

$('#finalize-btn').addEventListener('click', async () => {
  hidePopover();
  $('#clean-processing-text').textContent = 'Creating the cleaned document…';
  showStage('panel-clean', 'clean-processing');
  try {
    const body = new FormData();
    body.append('session_id', cleanState.sessionId);
    body.append('excluded_ids', Array.from(cleanState.excluded).join(','));
    const res = await fetch('/api/clean/finalize', { method: 'POST', body });
    if (!res.ok) throw await responseError(res);
    const data = await res.json();
    $('#download-cleaned').href = data.cleaned_url;
    $('#download-cleaned').setAttribute('download', data.cleaned_name);
    $('#download-mapping').href = data.mapping_url;
    $('#download-mapping').setAttribute('download', data.mapping_name);
    const kept = cleanState.excluded.size;
    const editCount = [...cleanState.customFakes.keys()].filter((id) => !cleanState.excluded.has(id)).length;
    $('#clean-done-summary').innerHTML = [
      ['Cleaned document', data.cleaned_name],
      ['Mapping file', data.mapping_name],
      ['Replaced', `${plural(data.kept_entity_count, 'detail')}${editCount ? `, ${editCount} edited by you` : ''}`],
      ['Kept as is', plural(kept, 'detail')],
    ].map(([k, v]) => `<dt>${k}</dt><dd>${escapeHtml(v)}</dd>`).join('');
    renderLeftovers(data.leftovers);
    showStage('panel-clean', 'clean-done');
  } catch (err) {
    showCleanError(err);
  }
});

/** Where in the file a leftover is, from the name of the part it was found in. */
function partLabel(where) {
  if (where === 'text') return 'the text';
  return [
    [/\.rels$/, 'a link address'],
    [/glossary/, 'saved building blocks (Quick Parts)'],
    [/document\.xml$/, 'the document text'],
    [/header\d*\.xml$/, 'a page header'],
    [/footer\d*\.xml$/, 'a page footer'],
    [/footnotes\.xml$/, 'a footnote'],
    [/endnotes\.xml$/, 'an endnote'],
    [/comments\w*\.xml$/, 'a comment'],
    [/charts?\//, 'a chart'],
    [/diagrams\//, 'a SmartArt graphic'],
    [/^docProps\//, 'the document properties'],
  ].find(([re]) => re.test(where))?.[1] || 'a hidden part of the Word file';
}

/** Warn about original values that are still in the cleaned file. The server may not send a list. */
function renderLeftovers(leftovers) {
  const places = new Map();
  for (const l of leftovers || []) {
    if (!places.has(l.value)) places.set(l.value, new Set());
    places.get(l.value).add(partLabel(l.where));
  }
  const n = places.size;
  $('#clean-leftovers').hidden = n === 0;
  $('#clean-done-title').textContent = n ? 'Check the cleaned document before you share it' : 'Your cleaned document is ready';
  if (!n) return;
  $('#clean-leftovers-title').textContent =
    `Very high risk: ${plural(n, 'original detail')} ${n === 1 ? 'is' : 'are'} still in the cleaned document`;
  $('#clean-leftovers-list').innerHTML = [...places].map(([value, where]) =>
    `<li><strong>${escapeHtml(value)}</strong> in ${escapeHtml([...where].join(' and '))}</li>`).join('');
}

$('#cancel-btn').addEventListener('click', resetCleanFlow);
$('#clean-again-btn').addEventListener('click', resetCleanFlow);
$('#clean-error-reset').addEventListener('click', resetCleanFlow);

function resetCleanFlow() {
  hidePopover();
  closeSession(cleanState.sessionId);
  cleanState.sessionId = null;
  cleanState.entities = [];
  cleanState.candidates = [];
  cleanState.document = [];
  cleanState.excluded = new Set();
  cleanState.customFakes = new Map();
  cleanState.currentFakes = new Map();
  cleanState.sort = { key: null, dir: 1 };
  cleanState.filter = { text: '', type: '', status: '' };
  $('#filter-text').value = '';
  $('#filter-status').value = '';
  $('#file-clean').value = '';
  $('#add-term-input').value = '';
  $('#add-term-msg').hidden = true;
  $('#show-originals').checked = false;
  toggleAddTerm(false);
  showStage('panel-clean', 'clean-upload');
}

function showCleanError(err) {
  $('#clean-error-msg').textContent = (err && err.message) || String(err);
  showStage('panel-clean', 'clean-error');
}

// ---- Restore flow -------------------------------------------------------

const RESTORE_DOC_HINT = 'Word (.docx), text (.txt) or Markdown (.md)';
const RESTORE_MAPPING_HINT = 'The file ending in _MAPPING.json, saved when you cleaned the document';
$('#restore-doc-name').textContent = RESTORE_DOC_HINT;
$('#restore-mapping-name').textContent = RESTORE_MAPPING_HINT;

const restoreState = { doc: null, mapping: null, sessionId: null };

function closeSession(sessionId) {
  if (!sessionId) return;
  try {
    navigator.sendBeacon(`/api/session/${sessionId}/close`);
  } catch (_) {
    fetch(`/api/session/${sessionId}/close`, { method: 'POST', keepalive: true }).catch(() => {});
  }
}

window.addEventListener('beforeunload', () => {
  closeSession(cleanState.sessionId);
  closeSession(restoreState.sessionId);
});

wireDropzone($('#dropzone-restore-doc'), $('#file-restore-doc'), (f) => {
  restoreState.doc = f;
  $('#restore-doc-name').textContent = f.name;
  $('#dropzone-restore-doc').classList.add('has-file');
  updateRestoreButton();
});
wireDropzone($('#dropzone-restore-mapping'), $('#file-restore-mapping'), (f) => {
  restoreState.mapping = f;
  $('#restore-mapping-name').textContent = f.name;
  $('#dropzone-restore-mapping').classList.add('has-file');
  updateRestoreButton();
});

function updateRestoreButton() {
  $('#restore-go').disabled = !(restoreState.doc && restoreState.mapping);
}

$('#restore-go').addEventListener('click', async () => {
  showStage('panel-restore', 'restore-processing');
  try {
    const body = new FormData();
    body.append('document', restoreState.doc);
    body.append('mapping', restoreState.mapping);
    const res = await fetch('/api/restore', { method: 'POST', body });
    if (!res.ok) throw await responseError(res);
    const data = await res.json();
    restoreState.sessionId = data.session_id;
    $('#download-restored').href = data.restored_url;
    $('#download-restored').setAttribute('download', data.restored_name);
    $('#download-audit').href = data.audit_url;
    $('#download-audit').setAttribute('download', data.audit_name);
    renderRestoreReport(data.report);
    showStage('panel-restore', 'restore-done');
  } catch (err) {
    $('#restore-error-msg').textContent = (err && err.message) || String(err);
    showStage('panel-restore', 'restore-error');
  }
});

function renderRestoreReport(report) {
  const box = $('#restore-report');
  box.innerHTML = '';

  const exactTotal = report.exact.reduce((n, h) => n + (h.count || 1), 0);
  box.appendChild(reportSection(
    `${plural(exactTotal, 'mention')} restored`, '', report.exact,
    (h) => `
      ${typeBadge(h.type)}
      <span>“${escapeHtml(h.fake)}” is back to <strong>${escapeHtml(h.original)}</strong></span>
      <span class="hint">${plural(h.count || 1, 'mention')}</span>`,
    true,
  ));

  if (report.fuzzy.length) {
    box.appendChild(reportSection(
      `${report.fuzzy.length} restored from a different spelling. Check that they are right.`, 'attention', report.fuzzy,
      (h) => `
        ${typeBadge(h.type)}
        <span>“${escapeHtml(h.matched_text)}” is back to <strong>${escapeHtml(h.original)}</strong></span>
        <span class="hint">the replacement was “${escapeHtml(h.fake || '')}”, ${Math.round(h.score)}% alike</span>`,
      true,
    ));
  }

  if (report.missing.length) {
    box.appendChild(reportSection(
      `${report.missing.length} not found in this document`, '', report.missing,
      (h) => `
        ${typeBadge(h.type)}
        <span>“${escapeHtml(h.fake)}” stands for <strong>${escapeHtml(h.original)}</strong></span>`,
      false,
      'This is normal when the assistant shortened the text. Check any you expected to see.',
    ));
  }
}

function reportSection(title, status, items, renderItem, open, hint = '') {
  const details = document.createElement('details');
  details.className = `card disclosure ${status}`;
  details.open = open;
  details.innerHTML = `
    <summary>${icon('chevron-right', 'chevron')}${escapeHtml(title)}</summary>
    ${hint ? `<p class="hint">${escapeHtml(hint)}</p>` : ''}
    <ul class="report-list">${items.map((h) => `<li>${renderItem(h)}</li>`).join('')}</ul>`;
  return details;
}

$('#restore-again-btn').addEventListener('click', resetRestoreFlow);
$('#restore-error-reset').addEventListener('click', resetRestoreFlow);

function resetRestoreFlow() {
  closeSession(restoreState.sessionId);
  restoreState.sessionId = null;
  restoreState.doc = null;
  restoreState.mapping = null;
  $('#file-restore-doc').value = '';
  $('#file-restore-mapping').value = '';
  $('#restore-doc-name').textContent = RESTORE_DOC_HINT;
  $('#restore-mapping-name').textContent = RESTORE_MAPPING_HINT;
  $('#dropzone-restore-doc').classList.remove('has-file');
  $('#dropzone-restore-mapping').classList.remove('has-file');
  updateRestoreButton();
  showStage('panel-restore', 'restore-upload');
}

// ---- Utilities ----------------------------------------------------------

function escapeHtml(s) {
  return String(s)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

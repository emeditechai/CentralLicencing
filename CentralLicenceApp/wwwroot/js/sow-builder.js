/*
 * Client Scope of Work – structured builder for the eMeditechPlus SOW template.
 * State lives in one object (from #sowTemplateData) and is posted as JSON in #sowTemplateJson.
 * The server validates it and generates the agreement HTML (SowTemplateRenderer).
 */
(function () {
    'use strict';
    const root = document.getElementById('sowBuilder');
    const dataEl = document.getElementById('sowTemplateData');
    if (!root || !dataEl) return;

    const state = JSON.parse(dataEl.textContent || '{}');
    const decisions = (root.dataset.decisions || '').split('|');
    const crStatuses = (root.dataset.crStatuses || '').split('|');
    const MAX_ROWS = 100;

    const num = v => (v === '' || v === null || v === undefined || isNaN(+v)) ? null : +v;
    const int = v => { const n = num(v); return n === null ? null : Math.round(n); };
    const money = v => (Math.round((v || 0) * 100) / 100).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const el = (tag, attrs, children) => {
        const e = document.createElement(tag);
        Object.entries(attrs || {}).forEach(([k, v]) => {
            if (k === 'class') e.className = v;
            else if (k === 'text') e.textContent = v;
            else if (k.startsWith('on')) e.addEventListener(k.substring(2), v);
            else if (v !== undefined && v !== null && v !== false) e.setAttribute(k, v === true ? '' : v);
        });
        (children || []).forEach(c => c && e.appendChild(c));
        return e;
    };

    // ── Table specs (column types: text, area, date, num, select, check, calc) ──
    const GRIDS = {
        VersionHistory: { cols: [
            { k: 'Version', label: 'Version', w: 80, list: 'sowVersionList' }, { k: 'Date', label: 'Date', type: 'date', w: 140 },
            { k: 'Author', label: 'Author', list: 'sowPeople' }, { k: 'ChangeSummary', label: 'Change summary', type: 'area' },
            { k: 'ReviewedBy', label: 'Reviewed by', list: 'sowPeople' }] },
        Approvals: { cols: [
            { k: 'Role', label: 'Role', list: 'sowRoles' }, { k: 'Name', label: 'Name', list: 'sowPeople' },
            { k: 'Organisation', label: 'Organisation' }, { k: 'Date', label: 'Date', type: 'date', w: 140 }] },
        Integrations: { cols: [
            { k: 'Integration', label: 'Integration', ph: 'e.g. Lab analyser (model) / ABDM / Tally' },
            { k: 'Purpose', label: 'Purpose', ph: 'e.g. Auto result import' },
            { k: 'Responsibility', label: 'Third-party access & cost', ph: 'Client / vendor / eMeditechPlus' }] },
        Services: { include: true, code: 'S', cols: [
            { k: 'Code', label: '#', w: 60 }, { k: 'Service', label: 'Service' },
            { k: 'Description', label: 'Description', type: 'area' }, { k: 'Effort', label: 'Effort / quantity', w: 150, ph: 'e.g. 3 days' }] },
        DemoCrs: { code: 'DCR-', pad: 3, cols: [
            { k: 'No', label: 'DCR No.', w: 90 }, { k: 'RaisedOn', label: 'Raised on', type: 'date', w: 135 }, { k: 'RaisedBy', label: 'Raised by', w: 110 },
            { k: 'Module', label: 'Product / module', w: 130 }, { k: 'Requirement', label: 'Requirement', type: 'area' },
            { k: 'Decision', label: 'Decision', type: 'select', options: decisions, w: 170 },
            { k: 'Effort', label: 'Effort (p-days)', type: 'num', w: 80 }, { k: 'Cost', label: 'Cost (₹)', type: 'num', w: 100 },
            { k: 'DeliveryDate', label: 'Committed date', type: 'date', w: 135 }, { k: 'Milestone', label: 'Release / milestone', w: 100 }] },
        Phases: { cols: [
            { k: 'Phase', label: 'Phase', w: 130 }, { k: 'Activities', label: 'Key activities', type: 'area' },
            { k: 'Entry', label: 'Entry criteria', type: 'area' }, { k: 'Exit', label: 'Exit criteria (milestone)', type: 'area' },
            { k: 'Target', label: 'Target date', w: 130, ph: 'T0 + 2 weeks' }] },
        Deliverables: { include: true, code: 'D', cols: [
            { k: 'Code', label: 'ID', w: 60 }, { k: 'Deliverable', label: 'Deliverable', type: 'area' }, { k: 'Format', label: 'Format', w: 95 },
            { k: 'Phase', label: 'Phase', w: 75 }, { k: 'Acceptance', label: 'Acceptance criteria', type: 'area' }, { k: 'Approver', label: 'Approver', w: 120 }] },
        Governance: { cols: [
            { k: 'Forum', label: 'Forum' }, { k: 'Frequency', label: 'Frequency' }, { k: 'Participants', label: 'Participants', type: 'area' }, { k: 'Output', label: 'Output', type: 'area' }] },
        CrLog: { code: 'CR-', pad: 3, cols: [
            { k: 'No', label: 'CR No.', w: 85 }, { k: 'Date', label: 'Date', type: 'date', w: 135 }, { k: 'RaisedBy', label: 'Raised by', w: 110 },
            { k: 'Description', label: 'Description', type: 'area' }, { k: 'Effort', label: 'Effort (p-days)', type: 'num', w: 80 },
            { k: 'Cost', label: 'Cost (₹)', type: 'num', w: 100 }, { k: 'ScheduleImpact', label: 'Schedule impact', w: 110 },
            { k: 'Status', label: 'Status', type: 'select', options: crStatuses, w: 110 }, { k: 'ApprovedBy', label: 'Approved by', w: 110 }] },
        Compliance: { include: true, cols: [
            { k: 'Law', label: 'Law / guideline', type: 'area' }, { k: 'RelevantTo', label: 'Relevant to' }, { k: 'How', label: 'How the SOW addresses it', type: 'area' }] },
        Fees: { cols: [
            { k: 'Item', label: 'Item', type: 'area' }, { k: 'Basis', label: 'Basis', w: 140, ph: 'One-time / per year' },
            { k: 'Quantity', label: 'Qty', type: 'num', w: 80 }, { k: 'Rate', label: 'Rate (₹)', type: 'num', w: 120 },
            { k: 'Amount', label: 'Amount (₹)', type: 'calc', w: 120, calc: r => (num(r.Quantity) !== null && num(r.Rate) !== null) ? money(r.Quantity * r.Rate) : '' }] },
        PaymentMilestones: { cols: [
            { k: 'Milestone', label: 'Milestone', w: 140 }, { k: 'Percent', label: '% of one-time fees', type: 'num', w: 130 }, { k: 'Trigger', label: 'Trigger' }] },
        Sla: { cols: [
            { k: 'Severity', label: 'Severity', w: 100 }, { k: 'Meaning', label: 'Meaning', type: 'area' }, { k: 'Response', label: 'Response', w: 110 },
            { k: 'Resolution', label: 'Resolution target', w: 130 }, { k: 'Hours', label: 'Support hours', w: 150 }] }
    };

    // ── Scalar fields ──
    function bindFields() {
        root.querySelectorAll('[data-f]').forEach(input => {
            const k = input.dataset.f;
            const isCheck = input.type === 'checkbox';
            const v = state[k];
            if (isCheck) input.checked = !!v;
            else {
                if (input.tagName === 'SELECT' && v && !Array.from(input.options).some(o => o.value === v))
                    input.appendChild(el('option', { text: v }));   // keep a custom value
                input.value = v ?? '';
            }
            input.addEventListener(isCheck || input.tagName === 'SELECT' ? 'change' : 'input', () => {
                // data-num without a decimal step = whole number (the server field is an int)
                state[k] = isCheck ? input.checked
                    : 'num' in input.dataset ? (input.getAttribute('step') ? num(input.value) : int(input.value))
                    : input.value;
                if (isCheck) applyShowIf();
                refreshTotals();
            });
        });
    }

    function applyShowIf() {
        root.querySelectorAll('[data-show-if]').forEach(c => c.classList.toggle('d-none', !state[c.dataset.showIf]));
    }

    // ── Editable tables ──
    function nextCode(spec, list) {
        if (!spec.code) return '';
        const n = list.reduce((max, r) => {
            const m = String(r.Code || r.No || '').match(/(\d+)\s*$/);
            return m ? Math.max(max, +m[1]) : max;
        }, 0) + 1;
        return spec.code + (spec.pad ? String(n).padStart(spec.pad, '0') : n);
    }

    function renderGrid(container) {
        const key = container.dataset.grid;
        const spec = GRIDS[key];
        const list = state[key] = state[key] || [];
        container.innerHTML = '';

        const head = el('tr', {}, [
            spec.include ? el('th', { class: 'sowb-c-check', title: 'Include', text: '✓' }) : null,
            ...spec.cols.map(c => el('th', { text: c.label, style: c.w ? `width:${c.w}px` : null })),
            el('th', { class: 'sowb-c-act' })
        ]);

        const rows = list.map((row, i) => {
            const calcCells = [];
            const tr = el('tr', { class: spec.include && !row.Included ? 'sowb-excluded' : '' });
            if (spec.include) {
                const cb = el('input', { type: 'checkbox', class: 'form-check-input', 'aria-label': 'Include row' });
                cb.checked = !!row.Included;
                cb.addEventListener('change', () => { row.Included = cb.checked; tr.classList.toggle('sowb-excluded', !cb.checked); refreshBadges(); });
                tr.appendChild(el('td', { class: 'sowb-c-check' }, [cb]));
            }
            spec.cols.forEach(c => {
                let input;
                if (c.type === 'calc') {
                    const span = el('span', { class: 'sowb-calc', text: c.calc(row) });
                    calcCells.push(() => span.textContent = c.calc(row));
                    tr.appendChild(el('td', {}, [span]));
                    return;
                }
                if (c.type === 'area') input = el('textarea', { class: 'form-control form-control-sm', rows: 2, maxlength: 2000 });
                else if (c.type === 'select') {
                    input = el('select', { class: 'form-select form-select-sm' }, [el('option', { value: '', text: '—' }), ...c.options.map(o => el('option', { text: o }))]);
                    if (row[c.k] && !c.options.includes(row[c.k])) input.appendChild(el('option', { text: row[c.k] }));
                }
                else input = el('input', {
                    class: 'form-control form-control-sm',
                    type: c.type === 'date' ? 'date' : c.type === 'num' ? 'number' : 'text',
                    step: c.type === 'num' ? 'any' : null, min: c.type === 'num' ? 0 : null,
                    maxlength: c.type ? null : 300, placeholder: c.ph || null
                });
                input.setAttribute('aria-label', c.label);
                if (c.list) { input.setAttribute('list', c.list); input.setAttribute('autocomplete', 'off'); }
                // A date column may hold free text from an old copy; show it as text instead of losing it.
                if (c.type === 'date' && row[c.k] && !/^\d{4}-\d{2}-\d{2}$/.test(row[c.k])) input.type = 'text';
                input.value = row[c.k] ?? '';
                input.addEventListener(c.type === 'select' ? 'change' : 'input', () => {
                    row[c.k] = c.type === 'num' ? num(input.value) : input.value;
                    calcCells.forEach(f => f());
                    refreshTotals();
                });
                tr.appendChild(el('td', {}, [input]));
            });
            const move = (d) => { const j = i + d; if (j < 0 || j >= list.length) return; [list[i], list[j]] = [list[j], list[i]]; renderGrid(container); };
            tr.appendChild(el('td', { class: 'sowb-c-act' }, [
                el('button', { type: 'button', class: 'btn btn-sm btn-link p-0', title: 'Move up', 'aria-label': 'Move up', onclick: () => move(-1) }, [el('i', { class: 'bi bi-arrow-up' })]),
                el('button', { type: 'button', class: 'btn btn-sm btn-link p-0', title: 'Move down', 'aria-label': 'Move down', onclick: () => move(1) }, [el('i', { class: 'bi bi-arrow-down' })]),
                el('button', { type: 'button', class: 'btn btn-sm btn-link p-0 text-danger', title: 'Remove', 'aria-label': 'Remove row', onclick: () => { list.splice(i, 1); renderGrid(container); refreshTotals(); } }, [el('i', { class: 'bi bi-x-lg' })])
            ]));
            return tr;
        });

        const table = el('table', { class: 'table table-sm sowb-grid mb-1' }, [el('thead', {}, [head]), el('tbody', {}, rows)]);
        if (list.length === 0)
            table.querySelector('tbody').appendChild(el('tr', {}, [el('td', { colspan: spec.cols.length + 2, class: 'text-muted small text-center py-2', text: 'No rows yet.' })]));

        const add = el('button', {
            type: 'button', class: 'btn btn-sm btn-outline-secondary', style: 'border-radius:8px;',
            onclick: () => {
                if (list.length >= MAX_ROWS) return;
                const row = {};
                spec.cols.forEach(c => { if (c.type !== 'calc') row[c.k] = c.type === 'num' ? null : ''; });
                if (spec.include) row.Included = true;
                if (spec.code) row[spec.cols[0].k] = nextCode(spec, list);
                list.push(row);
                renderGrid(container);
                container.querySelectorAll('tbody tr:last-child input, tbody tr:last-child textarea')[(spec.include ? 1 : 0) + (spec.code ? 1 : 0)]?.focus();
                refreshTotals();
            }
        }, [el('i', { class: 'bi bi-plus-lg me-1' }), document.createTextNode('Add row')]);

        container.appendChild(el('div', { class: 'table-responsive' }, [table]));
        container.appendChild(add);
        refreshBadges();
    }

    // ── Lists of text ──
    function renderList(container) {
        const key = container.dataset.list;
        const list = state[key] = state[key] || [];
        container.innerHTML = '';
        list.forEach((text, i) => {
            const input = el('input', { class: 'form-control form-control-sm', maxlength: 500, placeholder: container.dataset.placeholder || '', 'aria-label': 'Item ' + (i + 1) });
            input.value = text;
            input.addEventListener('input', () => list[i] = input.value);
            container.appendChild(el('div', { class: 'input-group input-group-sm mb-1' }, [
                el('span', { class: 'input-group-text', text: '•' }), input,
                el('button', { type: 'button', class: 'btn btn-outline-danger', title: 'Remove', 'aria-label': 'Remove item', onclick: () => { list.splice(i, 1); renderList(container); } }, [el('i', { class: 'bi bi-x-lg' })])
            ]));
        });
        container.appendChild(el('button', {
            type: 'button', class: 'btn btn-sm btn-outline-secondary', style: 'border-radius:8px;',
            onclick: () => { if (list.length >= MAX_ROWS) return; list.push(''); renderList(container); container.querySelectorAll('input')[list.length - 1]?.focus(); }
        }, [el('i', { class: 'bi bi-plus-lg me-1' }), document.createTextNode('Add item')]));
    }

    // ── Products and modules ──
    const productsBox = document.getElementById('sowProducts');
    function renderProducts() {
        const list = state.Products = state.Products || [];
        productsBox.innerHTML = '';
        list.forEach((p, i) => {
            p.Modules = p.Modules || [];
            const card = el('div', { class: 'sowb-product' + (p.Selected ? ' on' : '') });
            const sel = el('input', { type: 'checkbox', class: 'form-check-input', id: 'sowp' + i });
            sel.checked = !!p.Selected;
            sel.addEventListener('change', () => { p.Selected = sel.checked; card.classList.toggle('on', sel.checked); syncLaws(); refreshBadges(); refreshDocControl(); });

            const name = el('input', { class: 'form-control form-control-sm fw-semibold', maxlength: 80, placeholder: 'Product name', 'aria-label': 'Product name' });
            name.value = p.Name || '';
            name.addEventListener('input', () => { p.Name = name.value; refreshDocControl(); });
            const forInput = el('input', { class: 'form-control form-control-sm', maxlength: 200, placeholder: 'For (e.g. Pathology labs)', 'aria-label': 'Product is for' });
            forInput.value = p.For || '';
            forInput.addEventListener('input', () => p.For = forInput.value);
            const numIn = (k, label) => {
                const n = el('input', { type: 'number', min: 0, step: 1, class: 'form-control form-control-sm', placeholder: label, 'aria-label': label, title: label });
                n.value = p[k] ?? '';
                n.addEventListener('input', () => p[k] = int(n.value));
                return n;
            };

            const modules = el('div', { class: 'sowb-modules' });
            const drawModules = () => {
                modules.innerHTML = '';
                p.Modules.forEach((m, j) => {
                    const cb = el('input', { type: 'checkbox', class: 'form-check-input me-1' });
                    cb.checked = !!m.Selected;
                    cb.addEventListener('change', () => m.Selected = cb.checked);
                    const rm = el('button', { type: 'button', class: 'btn btn-link btn-sm p-0 ms-1 text-muted', title: 'Remove module', 'aria-label': 'Remove module ' + m.Name, onclick: () => { p.Modules.splice(j, 1); drawModules(); } }, [el('i', { class: 'bi bi-x' })]);
                    modules.appendChild(el('label', { class: 'sowb-module' }, [cb, document.createTextNode(m.Name), rm]));
                });
                const addIn = el('input', { class: 'form-control form-control-sm sowb-module-add', maxlength: 120, placeholder: '+ Add module, press Enter', 'aria-label': 'Add module' });
                addIn.addEventListener('keydown', e => {
                    if (e.key !== 'Enter') return;
                    e.preventDefault();
                    const v = addIn.value.trim();
                    if (!v || p.Modules.length >= MAX_ROWS) return;
                    p.Modules.push({ Name: v, Selected: true });
                    drawModules();
                    modules.querySelector('.sowb-module-add').focus();
                });
                modules.appendChild(addIn);
            };
            drawModules();

            const allNone = (v) => el('button', { type: 'button', class: 'btn btn-link btn-sm p-0', text: v ? 'All' : 'None', onclick: () => { p.Modules.forEach(m => m.Selected = v); drawModules(); } });

            card.appendChild(el('div', { class: 'd-flex flex-wrap gap-2 align-items-center' }, [
                el('div', { class: 'form-check form-switch mb-0', title: 'In scope' }, [sel, el('label', { class: 'form-check-label small', for: 'sowp' + i, text: 'In scope' })]),
                el('div', { style: 'flex:1 1 160px' }, [name]),
                el('div', { style: 'flex:2 1 220px' }, [forInput]),
                el('div', { style: 'width:95px' }, [numIn('Users', 'Users')]),
                el('div', { style: 'width:95px' }, [numIn('Branches', 'Branches')]),
                el('button', { type: 'button', class: 'btn btn-sm btn-link text-danger p-0', title: 'Remove product', 'aria-label': 'Remove product',
                    onclick: () => { if (confirm('Remove ' + (p.Name || 'this product') + '?')) { list.splice(i, 1); renderProducts(); } } }, [el('i', { class: 'bi bi-trash' })])
            ]));
            card.appendChild(el('div', { class: 'sowb-body' }, [
                el('div', { class: 'small text-muted mb-1' }, [document.createTextNode('Modules: '), allNone(true), document.createTextNode(' · '), allNone(false)]),
                modules
            ]));
            productsBox.appendChild(card);
        });
        refreshBadges();
    }
    // 9.3: laws tied to a product (e.g. NABL → ePathoPlus) follow that product: ticked when it is selected,
    // unticked when it is deselected. Laws for all products are left as the user set them.
    function syncLaws() {
        const laws = state.Compliance || [];
        let changed = false;
        (state.Products || []).forEach(p => {
            const name = (p.Name || '').trim().toLowerCase();
            if (!name) return;
            laws.forEach(l => {
                if ((l.RelevantTo || '').toLowerCase().includes(name) && !!l.Included !== !!p.Selected) { l.Included = !!p.Selected; changed = true; }
            });
        });
        if (changed) root.querySelectorAll('[data-grid="Compliance"]').forEach(renderGrid);
    }
    document.getElementById('sowAddProduct').addEventListener('click', () => {
        state.Products.push({ Name: '', For: '', Selected: true, Users: null, Branches: null, Modules: [] });
        renderProducts();
        productsBox.querySelector('.sowb-product:last-child input.fw-semibold')?.focus();
    });

    // ── Document control: auto values (Client, Product(s)) and auto-suggest lists ──
    const sowId = parseInt(root.dataset.sowId || '0', 10);
    const partySelect = document.getElementById('PartyId');
    const clientName = () => {
        const o = partySelect && partySelect.value ? partySelect.selectedOptions[0] : null;
        return o ? o.textContent.replace(/\s*\(inactive\)\s*$/, '').trim() : '';
    };
    const selectedProducts = () => (state.Products || []).filter(p => p.Selected && (p.Name || '').trim()).map(p => p.Name.trim());
    // Same rule as SowTemplateRenderer.DefaultDocumentId on the server.
    function clientCode(name) {
        const skip = ['PVT', 'LTD', 'LIMITED', 'PRIVATE', 'LLP', 'THE', 'AND'];
        const words = name.split(/[\s\-.,&()]+/).filter(w => w && !skip.includes(w.toUpperCase()));
        let code = words.length === 0 ? '' : words.length === 1
            ? words[0].replace(/[^A-Za-z0-9]/g, '').substring(0, 4)
            : words.map(w => w[0]).filter(c => /[A-Za-z0-9]/.test(c)).join('').substring(0, 5);
        return (code || 'CLIENT').toUpperCase();
    }
    function fillList(id, values) {
        const dl = document.getElementById(id);
        if (!dl) return;
        dl.innerHTML = '';
        [...new Set(values.filter(Boolean))].forEach(v => dl.appendChild(el('option', { value: v })));
    }
    function refreshDocControl() {
        const client = clientName();
        const products = selectedProducts();
        const prodText = products.join(' / ');
        const c = document.getElementById('dcClient');
        const p = document.getElementById('dcProducts');
        if (!c) return;
        c.textContent = client || 'Select the Client Name above';
        c.classList.toggle('empty', !client);
        p.textContent = prodText || 'None selected';
        p.parentElement.classList.toggle('empty', !prodText);

        const year = new Date().getFullYear();
        const code = client ? clientCode(client) : '[ClientCode]';
        const num = sowId > 0 ? String(sowId).padStart(3, '0') : '[NNN]';
        document.getElementById('dcDocIdPattern').textContent = `SOW-${code}-${year}-${num}` + (sowId > 0 ? '' : ' (number given on save)');
        fillList('sowDocIdList', sowId > 0 && client ? [`SOW-${code}-${year}-${num}`] : []);

        const agreement = (document.getElementById('AgreementName')?.value || '').trim();
        const prods = products.length > 1 ? products.slice(0, -1).join(', ') + ' and ' + products[products.length - 1] : products[0] || '';
        const sites = (state.Products || []).filter(x => x.Selected).reduce((n, x) => n + (num0(x.Branches)), 0);
        fillList('sowProjectList', [
            agreement,
            prods && client ? `${prods} implementation – ${client}` : '',
            prods && client ? `${client} – ${prods} implementation` : '',
            prods && sites > 0 ? `${prods} implementation – ${sites} site${sites > 1 ? 's' : ''}` : '',
            prods ? `${prods} implementation` : '',
            client ? `${client} – Scope of Work` : ''
        ]);

        // Versions: template stages plus the next minor / major after the highest one in the history.
        const versions = (state.VersionHistory || []).map(v => parseFloat(v.Version)).filter(v => !isNaN(v));
        const max = versions.length ? Math.max(...versions) : 0;
        fillList('sowVersionList', ['0.1', '0.2', '1.0', max ? (Math.round((max + 0.1) * 10) / 10).toFixed(1) : '', max ? (Math.floor(max) + 1).toFixed(1) : '']);
    }
    const num0 = v => num(v) || 0;
    if (partySelect) partySelect.addEventListener('change', refreshDocControl);
    document.getElementById('AgreementName')?.addEventListener('input', refreshDocControl);
    ['dcDocId', 'dcProject', 'dcVersion'].forEach(id => document.getElementById(id)?.addEventListener('focus', refreshDocControl));
    root.querySelectorAll('[data-goto]').forEach(b => b.addEventListener('click', () =>
        root.querySelector(`.sowb-nav-item[data-target="${b.dataset.goto}"]`)?.click()));

    // ── Version history: read-only (captured on save), in the template's layout, plus the row this save adds ──
    const initialStatus = state.Status || '';
    const isNewSow = parseInt(root.dataset.sowId || '0', 10) === 0;
    function nextVersion() {
        const hist = state.VersionHistory || [];
        const last = hist.length ? parseFloat(hist[hist.length - 1].Version) : NaN;
        const typed = parseFloat(state.Version);
        if (!hist.length) return !isNaN(typed) ? String(state.Version).trim() : '0.1';
        if (!isNaN(typed) && !isNaN(last) && typed > last) return String(state.Version).trim();
        if (state.Status === 'Baselined' && initialStatus !== 'Baselined' && (isNaN(last) || last < 1)) return '1.0';
        return ((isNaN(last) ? 0 : last) + 0.1).toFixed(1);
    }
    function fmtDate(v) {
        const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v || '');
        return m ? `${m[3]}-${m[2]}-${m[1]}` : (v || '');
    }
    function renderHistory() {
        const box = document.getElementById('sowHistory');
        if (!box) return;
        const note = (document.getElementById('VersionNote')?.value || '').trim();
        const statusChanged = state.Status !== initialStatus;
        const reviewed = statusChanged && (state.Status === 'Approved' || state.Status === 'Baselined');
        const today = new Date();
        const pending = {
            Version: nextVersion(),
            Date: `${String(today.getDate()).padStart(2, '0')}-${String(today.getMonth() + 1).padStart(2, '0')}-${today.getFullYear()}`,
            Author: 'You',
            ChangeSummary: note || (isNewSow ? 'Initial draft'
                : statusChanged && state.Status === 'Baselined' ? 'Baselined after client sign-off'
                : statusChanged && state.Status === 'Approved' ? 'Approved after internal review'
                : statusChanged && state.Status === 'Under review' ? 'Sent for internal review'
                : 'Changed sections, listed on save'),
            ReviewedBy: reviewed ? 'You' : ''
        };
        const row = (r, cls) => el('tr', { class: cls || '' }, ['Version', 'Date', 'Author', 'ChangeSummary', 'ReviewedBy']
            .map(k => el('td', { text: k === 'Date' && !cls ? fmtDate(r[k]) : (r[k] || '') })));
        box.innerHTML = '';
        box.appendChild(el('table', { class: 'sowb-kv sowb-history' }, [
            el('colgroup', {}, [15, 20, 14, 32, 19].map(w => el('col', { style: `width:${w}%` }))),
            el('thead', {}, [el('tr', {}, ['Version', 'Date', 'Author', 'Change summary', 'Reviewed by'].map(t => el('th', { text: t })))]),
            el('tbody', {}, [...(state.VersionHistory || []).map(r => row(r)), row(pending, 'pending')])
        ]));
    }
    document.getElementById('VersionNote')?.addEventListener('input', renderHistory);
    ['dcVersion', 'dcStatus'].forEach(id => {
        const f = document.getElementById(id);
        // after the field binding has updated the state
        if (f) ['input', 'change'].forEach(ev => f.addEventListener(ev, () => setTimeout(renderHistory)));
    });

    // ── Totals and badges ──
    function refreshTotals() {
        const sub = (state.Fees || []).reduce((s, f) => s + ((num(f.Quantity) !== null && num(f.Rate) !== null) ? Math.round(f.Quantity * f.Rate * 100) / 100 : 0), 0);
        const gst = Math.round(sub * (num(state.GstPercent) || 0)) / 100;
        document.getElementById('sowFeeSub').textContent = money(sub);
        document.getElementById('sowFeeGst').textContent = money(gst);
        document.getElementById('sowFeeTotal').textContent = money(sub + gst);

        const pct = (state.PaymentMilestones || []).reduce((s, m) => s + (num(m.Percent) || 0), 0);
        const badge = document.getElementById('sowPctTotal');
        const ok = (state.PaymentMilestones || []).length === 0 || Math.abs(pct - 100) < 0.001;
        badge.textContent = 'Total ' + (Math.round(pct * 100) / 100) + '%' + (ok ? '' : ' — must be 100%');
        badge.className = 'badge ms-1 ' + (ok ? 'bg-success-subtle text-success' : 'bg-danger-subtle text-danger');
        setBadge('s9', ok ? '' : '!', !ok);
    }

    function setBadge(id, text, warn) {
        const b = root.querySelector(`[data-badge="${id}"]`);
        if (!b) return;
        b.textContent = text;
        b.classList.toggle('warn', !!warn);
    }

    function refreshBadges() {
        const products = (state.Products || []).filter(p => p.Selected).length;
        setBadge('s2', products ? String(products) : '!', !products);
        const services = (state.Services || []).filter(s => s.Included).length;
        setBadge('s3', services ? String(services) : '!', !services);
        setBadge('s5', String((state.Deliverables || []).filter(s => s.Included).length));
    }

    // ── Section navigation ──
    root.querySelectorAll('.sowb-nav-item').forEach(btn => btn.addEventListener('click', () => {
        root.querySelectorAll('.sowb-nav-item').forEach(b => b.classList.toggle('active', b === btn));
        root.querySelectorAll('.sowb-pane').forEach(p => p.classList.toggle('active', p.dataset.pane === btn.dataset.target));
    }));

    // ── Mode switch: template / free text ──
    const modeTemplate = document.getElementById('modeTemplate');
    const modeFree = document.getElementById('modeFree');
    function applyMode() {
        const tpl = modeTemplate.checked;
        document.getElementById('sowBuilderCard').classList.toggle('d-none', !tpl);
        document.getElementById('contentLabelFree').classList.toggle('d-none', tpl);
        document.getElementById('contentLabelTemplate').classList.toggle('d-none', !tpl);
        const editor = document.querySelector('#quillEditor .ql-editor');
        if (editor) editor.dataset.placeholder = tpl
            ? 'Optional: any other terms, notes or special conditions for this client…'
            : 'Describe the scope of work, deliverables, responsibilities…';
    }
    [modeTemplate, modeFree].forEach(r => r && r.addEventListener('change', applyMode));

    // ── Client contact → sign-off name / client POC (only if still empty) ──
    const party = document.getElementById('PartyId');
    if (party) party.addEventListener('change', () => {
        const contact = party.selectedOptions[0]?.dataset.contact;
        if (!contact) return;
        let changed = false;
        if (!state.ClientSignName) { state.ClientSignName = contact; changed = true; }
        (state.Approvals || []).forEach(a => { if (a.Role === 'Client POC' && !a.Name) { a.Name = contact; changed = true; } });
        if (!changed) return;
        const f = root.querySelector('[data-f="ClientSignName"]');
        if (f) f.value = state.ClientSignName;
        root.querySelectorAll('[data-grid="Approvals"]').forEach(renderGrid);
    });

    // ── Preview ──
    const form = document.getElementById('sowForm');
    document.getElementById('sowPreviewBtn').addEventListener('click', async () => {
        const body = document.getElementById('sowPreviewBody');
        body.innerHTML = '<div class="text-center text-muted py-5"><div class="spinner-border spinner-border-sm me-2"></div>Building preview…</div>';
        bootstrap.Modal.getOrCreateInstance(document.getElementById('sowPreviewModal')).show();
        const fd = new FormData();
        ['__RequestVerificationToken', 'Id', 'PartyId', 'ImplementationStartDate', 'ImplementationEndDate', 'GoLiveDate'].forEach(n => {
            const f = form.querySelector(`[name="${n}"]`);
            if (f) fd.append(n, f.value);
        });
        fd.append('SowTemplateJson', JSON.stringify(state));
        fd.append('AgreementContent', typeof window.sowGetContentHtml === 'function' ? window.sowGetContentHtml() : '');
        try {
            const res = await fetch(root.dataset.previewUrl, { method: 'POST', body: fd, credentials: 'same-origin' });
            if (!res.ok) throw new Error((await res.json().catch(() => ({}))).error || 'Preview failed (' + res.status + ').');
            body.innerHTML = await res.text();
        } catch (e) {
            body.innerHTML = '';
            body.appendChild(el('div', { class: 'alert alert-danger', text: e.message || 'Preview failed.' }));
        }
    });

    // ── Submit: post the state as JSON ──
    form.addEventListener('submit', () => {
        document.getElementById('sowTemplateJson').value = JSON.stringify(state);
    });

    bindFields();
    applyShowIf();
    root.querySelectorAll('[data-grid]').forEach(renderGrid);
    root.querySelectorAll('[data-list]').forEach(renderList);
    renderProducts();
    refreshTotals();
    applyMode();
    refreshDocControl();
    renderHistory();
    window.sowBuilder = { state, applyMode };
})();

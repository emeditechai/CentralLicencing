// Ticket / task picker shared by the visit / call form and the support task form.
// ctx: { chosen, clientId(), userId(), empty } – empty is the hint while there is no client.
(function () {
    const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e; };
    async function getJson(url, params) {
        const q = new URLSearchParams(Object.entries(params).filter(([, v]) => v !== null && v !== undefined && v !== ''));
        const res = await fetch(url + '?' + q, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } });
        if (!res.ok || res.redirected) throw new Error();
        return res.json();
    }
    window.supportUi = { el, getJson };

    // ── Ticket / task picker: type to search, pick any number ──
    window.supportPicker = function (box, ctx) {
        const input = box.querySelector('input'), list = box.querySelector('[role="listbox"]'), chips = box.querySelector('.sc-chips');
        const { field, url, kind } = box.dataset;
        let chosen = ctx.chosen || [], items = [], active = -1, timer, request = 0, lastClient = ctx.clientId();

        function draw() {
            chips.replaceChildren(...chosen.map(x => {
                const chip = el('div', 'sc-chip'), text = el('span', 'text-truncate');
                text.append(el('strong', '', x.number), ' ' + x.title); text.title = x.title + ' (' + x.status + ')';
                const hidden = el('input'); hidden.type = 'hidden'; hidden.name = field; hidden.value = x.number;
                const remove = el('button', 'btn-close'); remove.type = 'button'; remove.setAttribute('aria-label', 'Remove ' + x.number);
                remove.addEventListener('click', () => { chosen = chosen.filter(y => y !== x); draw(); input.focus(); });
                chip.append(text, hidden, remove); return chip;
            }));
        }
        const open = on => { list.classList.toggle('show', on); input.setAttribute('aria-expanded', on); if (!on) { active = -1; input.removeAttribute('aria-activedescendant'); } };
        function say(text) { items = []; list.replaceChildren(el('div', 'px-2 py-2 small text-muted', text)); open(true); }
        function choose(x) { if (!chosen.some(y => y.number === x.number)) chosen.push(x); input.value = ''; draw(); open(false); request++; input.focus(); }
        function highlight(i) {
            active = i;
            [...list.children].forEach((e, n) => { e.classList.toggle('active', n === i); e.setAttribute('aria-selected', n === i); });
            if (i >= 0) { input.setAttribute('aria-activedescendant', list.children[i].id); list.children[i].scrollIntoView({ block: 'nearest' }); }
        }
        async function search() {
            const mine = ++request, q = input.value.trim();
            if (!ctx.clientId()) { say('Choose the client first.'); return; }
            try {
                const found = await getJson(url, { clientId: ctx.clientId(), userId: ctx.userId(), q });
                if (mine !== request || document.activeElement !== input) return;
                items = found.filter(x => !chosen.some(y => y.number === x.number)); active = -1;
                if (!items.length) { say(q ? 'No matching ' + kind + ' for this client. You can also type the full number.' : (chosen.length ? 'No other ' + kind + ' for this client.' : 'No ' + kind + ' for this client yet.') + ' Type a full number to find one.'); return; }
                list.replaceChildren(...items.map((x, n) => {
                    const o = el('div', 'dropdown-item rounded py-2'); o.id = field + 'Opt' + n; o.setAttribute('role', 'option'); o.style.cssText = 'cursor:pointer;white-space:normal;';
                    o.append(el('div', 'fw-semibold sc-opt', x.number + ' · ' + x.title), el('div', 'sc-opt-sub', x.status + (x.linked ? '' : ' · no client recorded')));
                    o.addEventListener('mousedown', e => { e.preventDefault(); choose(x); });
                    return o;
                }));
                open(true);
            } catch { if (mine === request) say('The list could not be loaded. Try again.'); }
        }
        input.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(search, 200); });
        input.addEventListener('focus', search);
        input.addEventListener('keydown', e => {
            const shown = list.classList.contains('show');
            if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                e.preventDefault(); if (!shown) { search(); return; }
                if (items.length) highlight((active + (e.key === 'ArrowDown' ? 1 : active < 0 ? 0 : -1) + items.length) % items.length);
            } else if (e.key === 'Enter') { e.preventDefault(); if (active >= 0) choose(items[active]); else if (items.length === 1) choose(items[0]); }
            else if (e.key === 'Escape') open(false);
        });
        input.addEventListener('blur', () => { clearTimeout(timer); request++; open(false); });
        draw();
        const ready = () => { input.disabled = !ctx.clientId(); input.placeholder = ctx.clientId() ? box.dataset.placeholder : ctx.empty || 'Choose the client first'; };
        ready();
        return {
            pending: () => input.value.trim(),
            set(list) { chosen = [...list]; lastClient = ctx.clientId(); input.value = ''; draw(); ready(); },
            clientChanged() {
                if (lastClient && lastClient !== ctx.clientId()) { chosen = chosen.filter(x => !x.linked); draw(); }   // those belong to the earlier client
                lastClient = ctx.clientId();
                ready();
            }
        };
    };
})();

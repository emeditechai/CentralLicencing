// Auto-suggest for the optional Offer Letter link on the user form (Views/User/_OfferLetterPicker.cshtml).
(function () {
    const box = document.getElementById('offerLetterPicker'); if (!box) return;
    const input = document.getElementById('offerLetterSearch'), hidden = document.getElementById('OfferLetterId');
    const list = document.getElementById('offerLetterList'), clear = document.getElementById('offerLetterClear');
    let chosen = { id: hidden.value, text: input.value }, items = [], active = -1, timer, request = 0;

    const open = on => { list.classList.toggle('show', on); input.setAttribute('aria-expanded', on); if (!on) { active = -1; input.removeAttribute('aria-activedescendant'); } };
    function choose(id, text) {
        chosen = { id: String(id), text }; hidden.value = id; input.value = text;
        clear.classList.toggle('d-none', !id); request++; clearTimeout(timer); open(false);
    }
    function message(text) {
        items = []; active = -1; list.innerHTML = '';
        const d = document.createElement('div'); d.className = 'px-2 py-2 small text-muted'; d.textContent = text; list.append(d); open(true);
    }
    function highlight(i) {
        active = i;
        [...list.children].forEach((el, n) => { el.classList.toggle('active', n === i); el.setAttribute('aria-selected', n === i); });
        if (i >= 0) { input.setAttribute('aria-activedescendant', list.children[i].id); list.children[i].scrollIntoView({ block: 'nearest' }); }
    }
    async function search() {
        const mine = ++request, typed = input.value.trim(), q = typed === chosen.text.trim() ? '' : typed;
        try {
            const res = await fetch(box.dataset.url + (box.dataset.url.includes('?') ? '&' : '?') + 'q=' + encodeURIComponent(q), { credentials: 'same-origin' });
            if (!res.ok || res.redirected) throw new Error();
            const data = await res.json(); if (mine !== request) return;      // a newer search has started
            if (!data.length) { message(q ? 'No matching letters.' : 'No letters available.'); return; }
            items = data; active = -1; list.innerHTML = '';
            data.forEach((x, n) => {
                const b = document.createElement('div'); b.className = 'dropdown-item rounded py-2'; b.id = 'offerLetterOpt' + n; b.setAttribute('role', 'option'); b.style.cursor = 'pointer'; b.style.whiteSpace = 'normal';
                const t = document.createElement('div'); t.className = 'fw-semibold'; t.style.fontSize = '.85rem'; t.textContent = x.text;
                const s = document.createElement('div'); s.style.cssText = 'font-size:.74rem;opacity:.75;'; s.textContent = x.detail;
                b.append(t, s);
                b.addEventListener('mousedown', e => { e.preventDefault(); choose(x.id, x.text); });
                list.append(b);
            });
            open(true);
        } catch { if (mine === request) message('Letters could not be loaded. Try again.'); }
    }
    input.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(search, 200); });
    input.addEventListener('focus', () => { input.select(); search(); });
    input.addEventListener('keydown', e => {
        const shown = list.classList.contains('show');
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault(); if (!shown) { search(); return; }
            if (items.length) highlight((active + (e.key === 'ArrowDown' ? 1 : active < 0 ? 0 : -1) + items.length) % items.length);
        } else if (e.key === 'Enter' && shown) { e.preventDefault(); if (active >= 0) choose(items[active].id, items[active].text); }
        else if (e.key === 'Escape' && shown) { e.preventDefault(); open(false); }
    });
    // Only a letter picked from the list counts: emptying the box removes the link, other text goes back to the last choice.
    input.addEventListener('blur', () => input.value.trim() ? choose(chosen.id, chosen.text) : choose('', ''));
    clear.addEventListener('click', () => choose('', ''));
    clear.classList.toggle('d-none', !hidden.value);
})();

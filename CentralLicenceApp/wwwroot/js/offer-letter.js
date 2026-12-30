// Offer / appointment letter form (Views/OfferLetter/Form.cshtml): rich text, {{fields}}, templates, tidy-up of pasted letters, preview.
(function () {
    const cfg = window.offerLetter, $ = id => document.getElementById(id), form = $('letterForm');
    const quill = new Quill('#quillEditor', { theme: 'snow', modules: { toolbar: '#quillToolbar' }, placeholder: 'Paste or write your letter here…' });
    const norm = s => s.toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');    // same rule as OfferLetterMerge.Normalize
    const reserved = new Set(cfg.reserved), values = cfg.values || {};
    const html = () => quill.getText().trim() ? quill.getSemanticHTML() : '';

    // ── The letter's own fields: one input for each {{Name}} that is not a standard field ──
    function fieldsInUse() {
        const found = new Map();
        for (const m of ($('Title').value + '\n' + quill.getText()).matchAll(/\{\{([^{}<>\n]{1,200})\}\}/g)) {
            const raw = m[1].replace(/\u00a0/g, ' '), bar = raw.indexOf('|');
            const name = (bar < 0 ? raw : raw.slice(0, bar)).trim(), key = norm(name);
            if (key && !reserved.has(key) && !found.has(key)) found.set(key, { name, def: bar < 0 ? '' : raw.slice(bar + 1).trim() });
        }
        return found;
    }
    // Fields such as "Offer Valid Until" or "Contract End Date" get a date picker; the letter keeps dd/mm/yyyy.
    const isDateField = name => /\b(date|until|till|deadline|expiry|dob)\b/i.test(name) && !/\btime\b/i.test(name);
    function toIso(v) {
        const m = /^(\d{1,2})[\/.-](\d{1,2})[\/.-](\d{4})$/.exec(v.trim()); if (!m) return '';
        const iso = `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}`, d = new Date(iso + 'T00:00:00Z');
        return !isNaN(d) && d.toISOString().startsWith(iso) ? iso : '';    // anything else stays as text
    }
    let shown = '';
    function syncFields() {
        const rows = $('customFieldRows'); if (!rows) return;            // templates have no values
        const found = fieldsInUse(), signature = JSON.stringify([...found]);
        if (signature === shown) return;
        shown = signature;
        rows.innerHTML = '';
        $('customFields').classList.toggle('d-none', !found.size);
        found.forEach((f, key) => {
            const col = document.createElement('div'); col.className = 'col-md-4';
            const label = document.createElement('label'); label.className = 'form-label small fw-semibold'; label.textContent = f.name; label.htmlFor = 'f_' + key;
            const value = key in values ? values[key] : f.def, asDate = isDateField(f.name) && (!value || toIso(value));
            const input = document.createElement(asDate ? 'input' : 'textarea');
            if (asDate) input.type = 'date'; else { input.rows = 1; input.maxLength = 1000; }
            input.className = 'form-control'; input.id = 'f_' + key; input.style.borderRadius = '10px';
            input.value = asDate ? toIso(value) : value;
            input.addEventListener('input', () => values[key] = asDate ? input.value.split('-').reverse().join('/') : input.value);
            col.append(label, input); rows.append(col);
        });
    }
    function commit() {
        $('contentHidden').value = html();
        const out = {};
        fieldsInUse().forEach((f, key) => out[key] = key in values ? values[key] : f.def);
        $('fieldsHidden').value = JSON.stringify(out);
    }
    let timer; const later = () => { clearTimeout(timer); timer = setTimeout(syncFields, 250); };
    quill.on('text-change', later); $('Title').addEventListener('input', later); syncFields();

    document.querySelectorAll('[data-field]').forEach(b => b.addEventListener('click', () => {
        const r = quill.getSelection(true); quill.insertText(r ? r.index : quill.getLength() - 1, b.dataset.field, 'user');
    }));

    // ── Tidy a pasted letter ──
    $('tidyBtn').addEventListener('click', () => {
        const before = quill.getText(); let fields = 0, removed = false;
        quill.history.cutoff();
        // End: the system adds the closing, signatures and acceptance box.
        let m = quill.getText().match(/(^|\n)[ \t]*(Yours (sincerely|faithfully|truly)|For [^\n]{2,80}\n\s*\n*[ \t]*Authori[sz]ed Signatory)/i);
        if (m) { const at = m.index + m[1].length; quill.deleteText(at, quill.getLength() - at - 1, 'user'); removed = true; }
        // Start: company name, address and heading above the "Date:" line.
        m = quill.getText().match(/(^|\n)[ \t]*Date\s*:/i);
        if (m && m.index > 0 && m.index < 400) { quill.deleteText(0, m.index + m[1].length, 'user'); removed = true; }
        // [Name] → {{Name}}, from the end so positions stay right.
        [...quill.getText().matchAll(/\[([^\[\]\n]{2,60})\]/g)].reverse().forEach(x => {
            const fmt = quill.getFormat(x.index, x[0].length);
            quill.deleteText(x.index, x[0].length, 'user'); quill.insertText(x.index, '{{' + x[1].trim() + '}}', fmt, 'user'); fields++;
        });
        quill.history.cutoff();
        $('tidyStatus').textContent = quill.getText() === before ? 'Nothing to tidy.' :
            [fields ? fields + ' field(s) created' : '', removed ? 'heading / signature lines removed' : ''].filter(Boolean).join(', ') + '. Press Ctrl+Z (⌘Z) in the letter to undo.';
        syncFields();
    });

    // ── Pictures ──
    function showPicture(part, url) {
        const box = $(part + 'Box'), img = box.querySelector('img');
        img.classList.toggle('d-none', !url); box.querySelector('span').classList.toggle('d-none', !!url); if (url) img.src = url;
        $(part + 'RemoveRow').classList.toggle('d-none', !url);
    }
    ['Header', 'Footer'].forEach(part => $(part + 'ImageFile').addEventListener('change', e => {
        const f = e.target.files[0]; if (!f) return;
        if (!/\.(png|jpe?g)$/i.test(f.name) || f.size > 5 * 1024 * 1024) { showAppAlert('warning', 'Picture not allowed', 'Choose a JPG or PNG picture up to 5 MB.'); e.target.value = ''; return; }
        $('Remove' + part + 'Image').checked = false; showPicture(part, URL.createObjectURL(f));
    }));

    // ── Signatories ──
    // Printed in the order they are ticked: the hidden fields in #sigOrder carry that order to the server.
    const checks = [...document.querySelectorAll('.sig-check')], sigBox = $('sigOrder');
    const offered = id => checks.some(c => +c.value === id);
    let sigOrder = [...sigBox.querySelectorAll('input')].map(i => +i.value).filter(offered);
    function drawSignatories() {
        sigBox.replaceChildren(...sigOrder.map(id => Object.assign(document.createElement('input'), { type: 'hidden', name: 'SignatoryUserIds', value: id })));
        checks.forEach(c => {
            const place = sigOrder.indexOf(+c.value), badge = c.parentElement.querySelector('.sig-no');
            c.checked = place >= 0;
            c.disabled = place < 0 && sigOrder.length >= cfg.maxSignatories;
            badge.textContent = place >= 0 ? place + 1 : ''; badge.hidden = place < 0;
        });
    }
    checks.forEach(c => c.addEventListener('change', () => {
        sigOrder = sigOrder.filter(id => id !== +c.value);
        if (c.checked) sigOrder.push(+c.value);
        drawSignatories();
    }));
    drawSignatories();

    // ── Template picker ──
    const picker = $('TemplateId'); let current = picker ? picker.value : '';
    picker?.addEventListener('change', async () => {
        const id = picker.value;
        if (!id) { current = ''; return; }
        if (quill.getText().trim() && !(await showAppConfirm({ icon: 'warning', title: 'Replace the letter?', html: 'The heading and letter will be replaced with this template. Candidate details are kept.', confirmText: 'Replace' }))) { picker.value = current; return; }
        try {
            const res = await fetch(cfg.templateUrl.replace(/0$/, encodeURIComponent(id)), { credentials: 'same-origin' });
            if (!res.ok) throw new Error();
            const t = await res.json();
            $('Title').value = t.title; quill.setContents([]); quill.clipboard.dangerouslyPasteHTML(0, t.letterContent);
            if (t.signatoryIds.length) { sigOrder = t.signatoryIds.filter(offered).slice(0, cfg.maxSignatories); drawSignatories(); }
            ['Header', 'Footer'].forEach(part => {
                const p = part.toLowerCase(); if (!t[p + 'ImagePath']) return;
                $(part + 'ImageFile').value = ''; $('Remove' + part + 'Image').checked = false;
                showPicture(part, t[p + 'ImagePath']);
                $(part + 'WidthPct').value = t[p + 'WidthPct'] ?? 100; $(part + 'HeightMm').value = t[p + 'HeightMm'] ?? ''; $(part + 'Stretch').checked = t[p + 'Stretch'];
                $('layoutCard').open = true;
            });
            if (t.watermarkText) { $('WatermarkText').value = t.watermarkText; $('WatermarkOpacity').value = t.watermarkOpacity ?? 12; }
            current = id; syncFields();
        } catch { picker.value = current; showAppAlert('error', 'Template not loaded', 'Check your connection and try again.'); }
    });

    // ── Preview (rendered by the server from what is on the form) ──
    $('previewBtn').addEventListener('click', async () => {
        commit();
        const fd = new FormData(form); fd.delete('HeaderImageFile'); fd.delete('FooterImageFile');
        $('previewBtn').disabled = true;
        try {
            const res = await fetch(cfg.previewUrl, { method: 'POST', body: fd, credentials: 'same-origin' });
            if (!res.ok || res.redirected) throw new Error();
            $('previewFrame').srcdoc = await res.text();
            bootstrap.Modal.getOrCreateInstance($('previewModal')).show();
        } catch { showAppAlert('error', 'Preview failed', 'Check your connection and try again.'); }
        finally { $('previewBtn').disabled = false; }
    });

    form.addEventListener('submit', commit);
})();

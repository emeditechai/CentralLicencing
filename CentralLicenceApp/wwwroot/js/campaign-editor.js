// Campaign message editor (Visual = Quill rich text, HTML = raw HTML) and the live Email / WhatsApp preview.
// Used by Views/Campaign/Create.cshtml and TemplateForm.cshtml with the _MessageEditor / _MessagePreview partials.
(function () {
    const $ = id => document.getElementById(id);

    window.createCampaignEditor = function () {
        const quill = new Quill('#quillEditor', { theme: 'snow', modules: { toolbar: '#quillToolbar' }, placeholder: 'Dear {{Name}}, …' });
        const ta = $('htmlEditor'), flag = $('bodyIsHtml');
        let mode = flag.value === 'true' ? 'html' : 'visual';
        const listeners = [];
        const changed = () => listeners.forEach(f => f());

        const quillHtml = () => quill.getText().trim().length ? quill.getSemanticHTML() : '';
        const pretty = html => html.replace(/(<\/(p|h[1-6]|ul|ol|li|div|blockquote)>)(?!\n)/gi, '$1\n').trim();

        function apply() {
            flag.value = mode === 'html' ? 'true' : 'false';
            $('visualWrap').classList.toggle('d-none', mode === 'html');
            $('htmlWrap').classList.toggle('d-none', mode !== 'html');
            document.querySelectorAll('[data-editor-mode]').forEach(b => {
                const on = b.dataset.editorMode === mode;
                b.classList.toggle('active', on); b.setAttribute('aria-pressed', on);
            });
        }

        async function setMode(m) {
            if (m === mode) return;
            if (m === 'html') {
                ta.value = pretty(quillHtml());
            } else if (ta.value.trim()) {
                const ok = await showAppConfirm({
                    icon: 'warning', title: 'Switch to the visual editor?', confirmText: 'Switch',
                    html: 'The visual editor keeps text, headings, bold / italic, colours, lists and links. ' +
                          'Tables, boxes, buttons, images and custom styles in your HTML will be <strong>removed</strong>.'
                });
                if (!ok) return;
                quill.setContents([]); quill.clipboard.dangerouslyPasteHTML(0, ta.value);
            } else {
                quill.setContents([]);
            }
            mode = m; apply(); changed();
            (mode === 'html' ? ta : quill).focus();
        }

        document.querySelectorAll('[data-editor-mode]').forEach(b => b.addEventListener('click', () => setMode(b.dataset.editorMode)));
        document.querySelectorAll('[data-insert]').forEach(b => b.addEventListener('click', () => {
            const r = quill.getSelection(true); quill.insertText(r ? r.index : quill.getLength(), b.dataset.insert, 'user');
        }));
        document.querySelectorAll('[data-insert-html]').forEach(b => b.addEventListener('click', () => {
            const snippet = b.dataset.insertHtml, s = ta.selectionStart, e = ta.selectionEnd;
            // Wrap the selected text in tag pairs (<strong></strong>), else insert at the caret.
            const pair = snippet.match(/^(<(\w+)[^>]*>)(<\/\2>)$/);
            const inner = ta.value.slice(s, e);
            const text = pair ? pair[1] + inner + pair[3] : snippet;
            ta.setRangeText(text, s, e, 'end');
            if (pair && !inner) ta.selectionStart = ta.selectionEnd = s + pair[1].length;
            ta.focus(); changed();
        }));
        quill.on('text-change', changed);
        ta.addEventListener('input', changed);
        apply();

        return {
            isHtml: () => mode === 'html',
            isEmpty: () => mode === 'html' ? !ta.value.trim() : !quill.getText().trim().length,
            html: () => mode === 'html' ? ta.value.trim() : quillHtml(),
            set(html, isHtml) {
                quill.setContents([]);
                if (isHtml) ta.value = html || '';
                else { ta.value = ''; quill.clipboard.dangerouslyPasteHTML(0, html || ''); }
                mode = isHtml ? 'html' : 'visual'; apply(); changed();
            },
            onChange(f) { listeners.push(f); },
            // Call before posting the form.
            commit(hiddenInput) { hiddenInput.value = this.html(); flag.value = mode === 'html' ? 'true' : 'false'; }
        };
    };

    // ── Preview ──────────────────────────────────────────────────────────
    const sample = { name: 'Mr. Rahul Sharma', company: 'Acme Hospital' };
    const fill = s => s.replace(/\{\{\s*(Name|Company)\s*\}\}/gi, (m, k) => sample[k.toLowerCase()]);
    const esc = s => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

    // WhatsApp formatting → HTML for the preview bubble (same rules WhatsApp uses: markers touch the words).
    function waFormat(text) {
        const edge = '(^|[\\s(\\[{"\'.,!?:;*_~-])', end = '(?=$|[\\s)\\]}"\'.,!?:;*_~-])';
        let h = esc(text);
        h = h.replace(/```([\s\S]+?)```/g, '<code>$1</code>');
        [['\\*', 'strong'], ['_', 'em'], ['~', 's']].forEach(([m, tag]) => {
            h = h.replace(new RegExp(edge + m + '(?!\\s)([^\\n]+?)(?<!\\s)' + m + end, 'g'), `$1<${tag}>$2</${tag}>`);
        });
        return h.replace(/(https?:\/\/[^\s<]+)/g, '<span style="color:#027eb5;text-decoration:underline;">$1</span>');
    }

    window.createCampaignPreview = function (opts) {
        // opts: { editor, previewUrl, token: () => antiforgery value, subject: () => string, image: () => url|null }
        let waTimer = null, waSeq = 0;

        async function renderWa() {
            const seq = ++waSeq;
            let body = '';
            if (!opts.editor.isEmpty()) {
                try {
                    const fd = new FormData();
                    fd.append('html', opts.editor.html().replace(/\{\{\s*Unsubscribe\s*\}\}/gi, ''));
                    fd.append('__RequestVerificationToken', opts.token());
                    const res = await fetch(opts.previewUrl, { method: 'POST', body: fd, credentials: 'same-origin' });
                    body = res.ok ? (await res.json()).text : '';
                } catch { body = ''; }
            }
            if (seq !== waSeq) return;                   // a newer edit is already being previewed
            const text = '*YOUR COMPANY*\n━━━━━━━━━━━━\n\n' + fill(body || 'Your message…') +
                '\n\n━━━━━━━━━━━━\n_To stop these messages, open:_\n(link)';
            $('pvWaText').innerHTML = waFormat(text);
            const img = opts.image();
            $('pvWaImg').classList.toggle('d-none', !img); if (img) $('pvWaImg').src = img;
            $('pvWaNote').textContent = img ? 'The picture is sent as a WhatsApp image with the message as its caption.' : '';
        }

        function sizeFrame() {
            const f = $('pvFrame');
            try { f.style.height = Math.min(Math.max(f.contentDocument.documentElement.scrollHeight + 4, 200), 1400) + 'px'; } catch { }
        }
        $('pvFrame').addEventListener('load', sizeFrame);

        function render() {
            const ed = opts.editor, img = opts.image();
            $('pvSubject').textContent = fill(opts.subject() || '(no subject)');
            const html = ed.isHtml();
            $('pvEmailRich').classList.toggle('d-none', html);
            $('pvFrame').classList.toggle('d-none', !html);
            if (html) {
                const doc = fill(ed.html() || '<p style="color:#94a3b8;font-family:sans-serif;">Your HTML…</p>').replace(/\{\{\s*Unsubscribe\s*\}\}/gi, '#');
                const note = /\{\{\s*Unsubscribe\s*\}\}/i.test(ed.html()) ? '' :
                    '<div style="font:11px Segoe UI,Arial,sans-serif;color:#94a3b8;text-align:center;padding:12px;">You are receiving this from your company. <u>Unsubscribe</u> from these emails.</div>';
                $('pvFrame').srcdoc = /<\/body>/i.test(doc) ? doc.replace(/<\/body>/i, note + '</body>') : doc + note;
            } else {
                $('pvBody').innerHTML = ed.isEmpty() ? '<p style="color:#94a3b8;">Your message…</p>' : fill(ed.html());
            }
            $('pvImgWrap').classList.toggle('d-none', !img); if (img) $('pvImg').src = img;
            clearTimeout(waTimer); waTimer = setTimeout(renderWa, 300);
        }

        document.querySelectorAll('[data-preview]').forEach(b => b.addEventListener('click', () => show(b.dataset.preview)));
        function show(which) {
            document.querySelectorAll('[data-preview]').forEach(x => {
                const on = x.dataset.preview === which; x.classList.toggle('active', on); x.setAttribute('aria-pressed', on);
            });
            $('pvEmail').classList.toggle('d-none', which !== 'email');
            $('pvWa').classList.toggle('d-none', which !== 'wa');
            if (which === 'email') sizeFrame();
        }

        opts.editor.onChange(render);
        return { render, show };
    };
})();

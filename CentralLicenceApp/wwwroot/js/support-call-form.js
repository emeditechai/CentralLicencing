// Visit / phone call form (Views/SupportCall/Form.cshtml): open tasks of the person, trips, bills, pay preview. Needs support-picker.js.
(function () {
    const form = document.getElementById('scForm'); if (!form) return;
    const $ = id => document.getElementById(id);
    const init = JSON.parse($('scInit').textContent), isNew = init.id === null, urls = form.dataset;
    const MAX_FILES = 5, MAX_BYTES = 5 * 1024 * 1024;
    let tasks = [], task = null, rate = null, files = [], payTimer, payRequest = 0, taskRequest = 0;

    const { el, getJson } = window.supportUi;
    const money = n => '₹' + Number(n).toLocaleString('en-IN', { minimumFractionDigits: n % 1 ? 2 : 0, maximumFractionDigits: 2 });
    const hours = m => [Math.floor(m / 60) ? Math.floor(m / 60) + ' h' : '', m % 60 ? (m % 60) + ' m' : ''].filter(Boolean).join(' ');
    const type = () => isNew ? task?.type || 'Visit' : init.type;
    const isVisit = () => type() === 'Visit';
    const userId = () => Number($('UserId').value) || 0;
    const clientId = () => (isNew ? task?.clientId : init.clientId) || 0;

    // ── Task: decides the client and the type ──
    async function loadTasks(keep) {
        const box = $('SupportTaskId'), mine = ++taskRequest;
        tasks = []; box.disabled = true; box.replaceChildren(new Option(userId() ? 'Loading…' : 'Choose the support person first', ''));
        if (userId()) {
            try { const list = await getJson(urls.tasks, { userId: userId() }); if (mine !== taskRequest) return; tasks = list; }
            catch { if (mine !== taskRequest) return; box.replaceChildren(new Option('Tasks could not be loaded. Reload the page.', '')); return; }
            box.replaceChildren(new Option(tasks.length ? 'Choose task' : 'No open task', ''), ...tasks.map(t => new Option(t.no + ' · ' + t.client + ' · ' + t.typeLabel + ' · ' + t.title, t.id)));
            box.disabled = !tasks.length;
            if (tasks.some(t => t.id === keep)) box.value = keep;
            else if (tasks.length === 1) box.value = tasks[0].id;
        }
        $('noTasks').classList.toggle('d-none', !userId() || tasks.length > 0);
        taskChanged();
    }
    function taskChanged() {
        task = tasks.find(t => String(t.id) === $('SupportTaskId').value) || null;
        $('taskBox').classList.toggle('d-none', !task);
        $('taskClient').textContent = task ? task.client + (task.city ? ', ' + task.city : '') : '';
        $('taskType').textContent = task?.typeLabel || ''; $('taskNote').textContent = task?.instructions || '';
        showContacts(task?.contacts || []);
        pickers[0].set(task?.tickets || []); pickers[1].set(task?.tasks || []);
        showType();
    }
    let contacts = [];
    function showContacts(list) {
        contacts = list;
        $('contactNames').replaceChildren(...list.map(k => { const o = el('option'); o.value = k.name; o.label = [k.role, k.mobile].filter(Boolean).join(', '); return o; }));
    }
    $('ContactName').addEventListener('input', () => {
        const k = contacts.find(x => x.name === $('ContactName').value);
        if (k?.mobile) $('ContactMobile').value = k.mobile;
    });
    const pickers = [...form.querySelectorAll('.sc-picker')].map(box => window.supportPicker(box, { chosen: init[box.dataset.field], clientId, userId, empty: 'Choose the task first' }));

    // ── Time and pay ──
    const clock = v => v ? Number(v.slice(0, 2)) * 60 + Number(v.slice(3, 5)) : null;
    function minutes() {
        if (!isVisit()) return parseInt($('Minutes').value, 10) || 0;
        const s = clock($('StartTime').value), e = clock($('EndTime').value);
        if (s === null || e === null) return 0;
        return e > s ? e - s : $('EndsNextDay').checked ? e - s + 1440 : 0;
    }
    function refresh() {
        const s = clock($('StartTime').value), e = clock($('EndTime').value);
        $('nextDayBox').classList.toggle('d-none', !isVisit() || s === null || e === null || e > s);
        const m = minutes();
        $('sumTime').textContent = m > 0 ? hours(m) : '-';
        clearTimeout(payTimer); payTimer = setTimeout(loadPay, 250);
    }
    async function loadPay() {
        const mine = ++payRequest;
        let pay = {};
        if (userId() && $('CallDate').value) {
            try { pay = await getJson(urls.pay, { userId: userId(), type: type(), date: $('CallDate').value, start: $('StartTime').value, minutes: minutes(), id: init.id }); } catch { pay = { text: '-' }; }
        }
        if (mine !== payRequest) return;
        $('sumPay').textContent = pay.text || '-';
        rate = pay.rate ?? null;
        $('rateHint').textContent = rate ? 'Own bike or car is paid at ' + money(rate) + ' per km. For everything else, enter what you spent.' : 'Enter what you spent on each trip.';
        drawTravel();
    }

    // ── Trips ──
    const cell = (row, f) => row.querySelector('[data-f="' + f + '"]');
    const trips = () => [...$('trips').children];
    function addTrip(t, focus) {
        const row = $('tripTemplate').content.firstElementChild.cloneNode(true);
        for (const f of ['FromPlace', 'ToPlace', 'TravelMode', 'DistanceKm', 'Amount']) {
            const input = cell(row, f);
            if (t && t[f] !== null && t[f] !== undefined) input.value = t[f];
            input.addEventListener('input', drawTravel);
            input.setAttribute('aria-label', input.dataset.label);
        }
        row.querySelector('[data-act="remove"]').addEventListener('click', () => { row.remove(); drawTravel(); });
        row.querySelector('[data-act="return"]').addEventListener('click', () => addTrip({
            FromPlace: cell(row, 'ToPlace').value, ToPlace: cell(row, 'FromPlace').value, TravelMode: cell(row, 'TravelMode').value, DistanceKm: cell(row, 'DistanceKm').value, Amount: cell(row, 'Amount').value
        }));
        $('trips').append(row); drawTravel();
        if (focus) cell(row, 'FromPlace').focus();
    }
    function drawTravel() {
        let total = 0;
        trips().forEach(row => {
            const byKm = rate && /^Own /.test(cell(row, 'TravelMode').value), amount = cell(row, 'Amount');
            if (byKm) { const km = parseFloat(cell(row, 'DistanceKm').value); amount.value = km > 0 ? (Math.round(km * rate * 100) / 100).toFixed(2) : ''; }
            amount.readOnly = !!byKm; amount.classList.toggle('bg-light', !!byKm);
            cell(row, 'DistanceKm').placeholder = byKm ? 'Required' : '';
            total += parseFloat(amount.value) || 0;
        });
        $('noTrips').classList.toggle('d-none', trips().length > 0);
        $('sumTravel').textContent = money(total);
    }
    $('addTrip').addEventListener('click', () => addTrip(trips().length ? null : { ToPlace: task?.client || init.clientName }, true));

    // ── Bills ──
    const kept = () => init.files.filter(f => !f.removed);
    function drawFiles() {
        const row = (name, size, href, remove) => {
            const r = el('div', 'd-flex align-items-center gap-2 border rounded-3 px-2 py-1 small');
            const t = el(href ? 'a' : 'span', 'text-truncate flex-grow-1', name); if (href) { t.href = href; t.target = '_blank'; t.rel = 'noopener'; }
            const b = el('button', 'btn-close'); b.type = 'button'; b.style.fontSize = '.65rem'; b.setAttribute('aria-label', 'Remove ' + name); b.addEventListener('click', remove);
            r.append(el('i', 'bi ' + (/\.pdf$/i.test(name) ? 'bi-file-earmark-pdf' : 'bi-image') + ' text-muted'), t, el('span', 'text-muted text-nowrap', Math.max(1, Math.round(size / 1024)) + ' KB'), b);
            return r;
        };
        $('bills').replaceChildren(...kept().map(f => row(f.name, f.size, f.url, () => { f.removed = true; drawFiles(); })),
            ...files.map(f => row(f.name, f.size, null, () => { files = files.filter(x => x !== f); drawFiles(); })));
        $('billInput').disabled = kept().length + files.length >= MAX_FILES;
    }
    /** Phone photos are often larger than the limit: make them smaller, still easy to read. */
    async function smaller(file) {
        if (!/^image\/(jpeg|png|webp)$/.test(file.type) || file.size < 1.5 * 1024 * 1024) return file;
        try {
            const img = await createImageBitmap(file), scale = Math.min(1, 2000 / Math.max(img.width, img.height));
            const canvas = el('canvas'); canvas.width = Math.round(img.width * scale); canvas.height = Math.round(img.height * scale);
            const g = canvas.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, canvas.width, canvas.height); g.drawImage(img, 0, 0, canvas.width, canvas.height);
            const blob = await new Promise(done => canvas.toBlob(done, 'image/jpeg', .85));
            return blob && blob.size < file.size ? new File([blob], file.name.replace(/\.\w+$/, '') + '.jpg', { type: 'image/jpeg' }) : file;
        } catch { return file; }
    }
    $('billInput').addEventListener('change', async () => {
        const picked = [...$('billInput').files], problems = []; $('billInput').value = '';
        $('saveBtn').disabled = true;
        for (const original of picked) {
            if (kept().length + files.length >= MAX_FILES) { problems.push('At most ' + MAX_FILES + ' bills can be attached.'); break; }
            if (!/\.(jpe?g|png|webp|pdf)$/i.test(original.name)) { problems.push(original.name + ': only JPG, PNG, WEBP and PDF files are allowed.'); continue; }
            const f = await smaller(original);
            if (f.size > MAX_BYTES) { problems.push(original.name + ' is larger than 5 MB.'); continue; }
            files.push(f);
        }
        $('saveBtn').disabled = false;
        drawFiles();
        if (problems.length) showAppAlert('warning', 'Not attached', problems.map(p => el('div', '', p).outerHTML).join(''));
    });

    // ── Type, save ──
    function showType() {
        form.querySelectorAll('[data-for]').forEach(e => e.classList.toggle('d-none', e.dataset.for !== type()));
        $('contactLabel').textContent = isVisit() ? 'Met with' : 'Spoke to';
        if (isNew) $('scTitle').textContent = isVisit() ? 'Log a Visit' : 'Log a Phone Call';
        refresh();
    }
    form.addEventListener('submit', e => {
        e.preventDefault();
        if ($('saveBtn').disabled) return;
        const typed = pickers.map(p => p.pending()).filter(Boolean);
        if (typed.length) { showAppAlert('warning', 'Pick it from the list', 'You typed “' + el('i', '', typed[0]).innerHTML + '” for a ticket or task but did not pick it. Pick it from the list, or clear the box.'); return; }
        const data = new FormData(form);
        if (isVisit()) {
            trips().forEach((row, i) => ['FromPlace', 'ToPlace', 'TravelMode', 'DistanceKm', 'Amount'].forEach(f => data.append('Trips[' + i + '].' + f, cell(row, f).value)));
            files.forEach(f => data.append('Files', f, f.name));
            init.files.filter(f => f.removed).forEach(f => data.append('RemoveFileIds', f.id));
        }
        postInBackground(form, data, $('saveBtn'));
    });
    if (isNew) {
        if ($('UserId').tagName === 'SELECT') $('UserId').addEventListener('change', () => loadTasks(null));
        $('SupportTaskId').addEventListener('change', taskChanged);
    }
    ['CallDate', 'StartTime', 'EndTime', 'EndsNextDay', 'Minutes'].forEach(id => $(id).addEventListener('input', refresh));

    init.trips.forEach(t => addTrip(t));
    drawFiles(); drawTravel(); showType();
    if (isNew) loadTasks(init.taskId); else showContacts(init.contacts);
})();

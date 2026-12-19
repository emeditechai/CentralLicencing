// Posts a form in the background. The server answers { url } or { errors: [...] }, so a problem never clears what was typed or chosen.
window.postInBackground = async function (form, data, button) {
    const esc = s => { const d = document.createElement('div'); d.textContent = s ?? ''; return d.innerHTML; };
    button.disabled = true;
    let leaving = false;
    try {
        const res = await fetch(form.action, { method: 'POST', body: data, credentials: 'same-origin', headers: { 'Accept': 'application/json', 'X-Requested-With': 'fetch' } });
        const body = !res.redirected && (res.headers.get('content-type') || '').includes('json') ? await res.json() : null;
        if (res.ok && body?.url) { leaving = true; location.href = body.url; return; }
        if (body?.errors) {
            showAppAlert('warning', 'Please check', body.errors.length === 1 ? esc(body.errors[0]) : '<ul class="text-start mb-0">' + body.errors.map(x => '<li>' + esc(x) + '</li>').join('') + '</ul>');
        } else {
            showAppAlert('error', 'Not saved', body?.message ? esc(body.message)
                : res.redirected || res.status === 400 ? 'Your sign-in may have expired. Sign in again in another tab, then save again here.'
                : res.status === 413 ? 'The files are too large. Attach smaller pictures.' : 'Something went wrong. Please try again.');
        }
    } catch {
        showAppAlert('error', 'No answer from the server', 'Check your connection. Before saving again, look at the list in case it was already saved.');
    } finally {
        if (!leaving) button.disabled = false;
    }
};

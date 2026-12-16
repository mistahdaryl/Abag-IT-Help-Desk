// Abag front-end behaviour. Plain JavaScript using the browser Fetch API (AJAX); no external libraries.
(() => {
    "use strict";

    const csrf = () => document.querySelector('meta[name="csrf-token"]')?.content ?? "";
    const AJAX = { "X-Requested-With": "XMLHttpRequest" };

    // Delegate so the monitor keeps working after a live ticket refresh.
    document.addEventListener("keydown", event => {
        const step = event.target.closest(".flow-btn");
        if (!step || event.altKey || event.ctrlKey || event.metaKey) return;
        const steps = [...step.closest("ol").querySelectorAll(".flow-btn")];
        const index = steps.indexOf(step);
        const next = { Home: 0, End: steps.length - 1, ArrowLeft: index - 1, ArrowRight: index + 1 };
        if (!Object.hasOwn(next, event.key)) return;
        event.preventDefault();
        steps[(next[event.key] + steps.length) % steps.length].focus();
    });

    // Native buttons also dispatch click for Enter and Space.
    document.addEventListener("click", event => {
        const step = event.target.closest(".flow-btn");
        if (!step) return;
        const rail = step.closest(".flow-rail");
        const info = rail.querySelector("#stage-info");
        const collapse = step.getAttribute("aria-expanded") === "true";
        rail.querySelector('[aria-expanded="true"]')?.setAttribute("aria-expanded", "false");
        info.hidden = collapse;
        if (collapse) return;
        step.setAttribute("aria-expanded", "true");
        info.querySelector("strong").textContent = step.querySelector(".flow-label").textContent;
        info.querySelector("span").textContent = step.dataset.summary;
        const link = info.querySelector("a");
        link.hidden = !step.dataset.event;
        if (!link.hidden) link.href = "#" + step.dataset.event;
    });

    // ---------- Toast messages (NTF-1) ----------
    const toastHost = document.getElementById("toasts");
    const ICONS = { success: "check-circle", error: "alert", warning: "alert", info: "info" };

    function toast(message, type = "success") {
        if (!toastHost || !message) return;
        const el = document.createElement("div");
        el.className = `toast toast-${type}`;
        el.setAttribute("role", type === "error" ? "alert" : "status");
        el.innerHTML = `<svg class="i" aria-hidden="true"><use href="#i-${ICONS[type] ?? "info"}"></use></svg><span></span>` +
            `<button type="button" class="toast-x" aria-label="Dismiss">&times;</button>`;
        el.querySelector("span").textContent = message;
        el.querySelector(".toast-x").addEventListener("click", () => el.remove());
        toastHost.appendChild(el);
        setTimeout(() => el.remove(), type === "error" ? 9000 : 5000);
    }
    window.abag = { toast };

    document.querySelectorAll("[data-toast]").forEach(el => toast(el.dataset.toast, el.dataset.toastType));

    // ---------- Login / registration curved panel ----------
    document.querySelectorAll("[data-auth-switcher]").forEach(root => {
        const routes = {
            login: new URL(root.dataset.loginUrl, location.origin),
            register: new URL(root.dataset.registerUrl, location.origin)
        };
        const panels = [...root.querySelectorAll("[data-auth-form]")];
        const messages = [...root.querySelectorAll("[data-auth-message]")];

        const applyMode = (mode, pushHistory) => {
            if (!(mode in routes)) return;
            const changed = root.dataset.authState !== mode;
            const registering = mode === "register";
            root.classList.toggle("auth--register", registering);
            root.classList.toggle("auth--login", !registering);
            root.dataset.authState = mode;

            panels.forEach(panel => {
                const inactive = panel.dataset.authForm !== mode;
                panel.inert = inactive;
                panel.setAttribute("aria-hidden", String(inactive));
                panel.querySelector("form.auth-form")?.classList.toggle("form", !inactive);
            });
            messages.forEach(message => {
                const inactive = message.dataset.authMessage !== mode;
                message.inert = inactive;
                message.setAttribute("aria-hidden", String(inactive));
            });

            if (pushHistory && location.pathname !== routes[mode].pathname) {
                history.pushState({ abagAuthMode: mode }, "", routes[mode].pathname);
            }
            document.title = root.dataset[`${mode}Title`] || document.title;
            if (changed) root.querySelector(`[data-auth-form="${mode}"] h1`)?.focus({ preventScroll: true });
        };

        root.querySelectorAll("[data-auth-toggle]").forEach(link => {
            link.addEventListener("click", event => {
                if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
                event.preventDefault();
                applyMode(link.dataset.authToggle, true);
            });
        });

        const currentPath = location.pathname.toLowerCase();
        if (currentPath === routes.login.pathname.toLowerCase()) applyMode("login", false);
        else if (currentPath === routes.register.pathname.toLowerCase()) applyMode("register", false);
        window.addEventListener("popstate", () => {
            const path = location.pathname.toLowerCase();
            if (path === routes.login.pathname.toLowerCase()) applyMode("login", false);
            else if (path === routes.register.pathname.toLowerCase()) applyMode("register", false);
            else location.reload();
        });
    });

    document.addEventListener("click", event => {
        const toggle = event.target.closest?.("[data-password-toggle]");
        if (!toggle) return;
        const input = document.getElementById(toggle.dataset.passwordToggle);
        if (!(input instanceof HTMLInputElement)) return;

        const show = input.type === "password";
        input.type = show ? "text" : "password";
        toggle.setAttribute("aria-label", show ? "Hide password" : "Show password");
        toggle.setAttribute("aria-pressed", String(show));
        toggle.querySelector("use")?.setAttribute("href", show ? "#i-eye" : "#i-eye-off");
    });

    // ---------- Confirmation dialog (NTF-2, USR-4) ----------
    const dlg = document.getElementById("confirm-dialog");

    function confirmAsk(message, okLabel, danger) {
        if (!dlg || typeof dlg.showModal !== "function") return Promise.resolve(window.confirm(message));
        dlg.querySelector("#confirm-text").textContent = message;
        const ok = dlg.querySelector("#confirm-ok");
        ok.textContent = okLabel || "Confirm";
        ok.className = "btn " + (danger ? "btn-danger" : "btn-primary");
        dlg.classList.toggle("is-danger", !!danger);
        dlg.returnValue = "";
        dlg.showModal();
        return new Promise(resolve => dlg.addEventListener("close", () => resolve(dlg.returnValue === "ok"), { once: true }));
    }

    // ---------- Forms: confirm first, then submit normally or through AJAX ----------
    document.addEventListener("submit", async (e) => {
        const form = e.target;
        if (!(form instanceof HTMLFormElement) || form.method.toLowerCase() === "dialog") return;

        if (form.dataset.confirm) {
            if (form.dataset.confirmed === "1") {
                delete form.dataset.confirmed;
            } else {
                e.preventDefault();
                closeMenus();
                const ok = await confirmAsk(form.dataset.confirm, form.dataset.confirmOk, form.hasAttribute("data-confirm-danger"));
                if (ok) {
                    form.dataset.confirmed = "1";
                    form.requestSubmit(e.submitter ?? undefined);
                }
                return;
            }
        }

        if (form.hasAttribute("data-ajax")) {
            e.preventDefault();
            await ajaxSubmit(form, e.submitter);
            return;
        }

        // Normal post: prevent double submits.
        if (form.hasAttribute("data-once")) {
            if (form.dataset.sent === "1") { e.preventDefault(); return; }
            form.dataset.sent = "1";
            form.querySelectorAll("button[type=submit], button:not([type])").forEach(b => b.disabled = true);
        }
    });

    async function ajaxSubmit(form, submitter) {
        const body = new FormData(form, submitter ?? undefined);
        const buttons = [...form.querySelectorAll("button, select")];
        buttons.forEach(b => b.disabled = true);
        form.classList.add("is-busy");
        try {
            const res = await fetch(form.action, {
                method: "POST",
                body,
                credentials: "same-origin",
                headers: { ...AJAX, RequestVerificationToken: csrf() }
            });
            if (res.status === 401) {
                location.href = "/Account/Login?ReturnUrl=" + encodeURIComponent(location.pathname + location.search);
                return;
            }
            let data = {};
            try { data = await res.json(); } catch { /* not JSON */ }

            if (!res.ok || data.ok === false) {
                toast(data.message || (res.status === 403 ? "You don't have permission to do that." : "Something went wrong. Please try again."), "error");
                if (res.status === 409) await refreshLive();
                return;
            }
            if (data.redirect) { location.href = data.redirect; return; }

            form.closest("dialog")?.close();
            if (form.hasAttribute("data-reset")) form.reset();
            toast(data.message || "Saved.", "success");
            await refreshLive();
        } catch {
            toast("Couldn't reach the server. Check your connection and try again.", "error");
        } finally {
            buttons.forEach(b => b.disabled = false);
            form.classList.remove("is-busy");
        }
    }

    // Re-fetch the current page and swap the [data-live] regions, so updates appear without a full reload.
    async function refreshLive() {
        const regions = document.querySelectorAll("[data-live]");
        if (!regions.length) return;
        try {
            const res = await fetch(location.href, { credentials: "same-origin" });
            if (!res.ok) return;
            const doc = new DOMParser().parseFromString(await res.text(), "text/html");
            regions.forEach(r => {
                const fresh = doc.querySelector(`[data-live="${r.dataset.live}"]`);
                if (fresh) r.replaceWith(document.importNode(fresh, true));
            });
            initCounters(document);
        } catch { /* keep current content */ }
    }

    // Selects marked data-autosubmit (e.g. priority on the ticket page) save on change.
    document.addEventListener("change", (e) => {
        const form = e.target.closest?.("form[data-autosubmit]");
        if (form && e.target.tagName === "SELECT") form.requestSubmit();
    });

    // ---------- Live filtering of lists (FLT-3) ----------
    document.querySelectorAll("form[data-filter]").forEach(form => {
        const target = document.querySelector(form.dataset.filter);
        if (!target) return;
        let timer, controller;

        const run = async (page) => {
            const params = new URLSearchParams(new FormData(form));
            for (const [k, v] of [...params]) if (v === "") params.delete(k);
            if (page) params.set("page", page);
            const url = form.getAttribute("action") + (params.toString() ? "?" + params : "");
            controller?.abort();
            controller = new AbortController();
            target.classList.add("is-loading");
            target.setAttribute("aria-busy", "true");
            try {
                const res = await fetch(url, { headers: AJAX, credentials: "same-origin", signal: controller.signal });
                if (!res.ok) throw new Error(String(res.status));
                target.innerHTML = await res.text();
                history.replaceState(null, "", url);
            } catch (err) {
                if (err.name !== "AbortError") toast("Couldn't load the list. Please try again.", "error");
            } finally {
                target.classList.remove("is-loading");
                target.removeAttribute("aria-busy");
            }
        };

        form.addEventListener("input", (e) => {
            if (e.target.matches("input[type=search], input[type=text]")) {
                clearTimeout(timer);
                timer = setTimeout(() => run(), 300);
            }
        });
        form.addEventListener("change", (e) => { if (e.target.tagName === "SELECT") run(); });
        form.addEventListener("submit", (e) => { e.preventDefault(); run(); });
        target.addEventListener("click", (e) => {
            const a = e.target.closest("a[data-page]");
            if (!a) return;
            e.preventDefault();
            run(a.dataset.page);
            target.scrollIntoView({ behavior: "smooth", block: "start" });
        });
    });

    // ---------- Sections that load after the page with placeholders (Home dashboard) ----------
    document.querySelectorAll("[data-load]").forEach(load);

    async function load(el) {
        try {
            const res = await fetch(el.dataset.load, { headers: AJAX, credentials: "same-origin" });
            if (!res.ok) throw new Error(String(res.status));
            el.innerHTML = await res.text();
        } catch {
            el.innerHTML = `<div class="card load-error" role="alert"><span>Couldn't load this section.</span>` +
                `<button type="button" class="btn btn-ghost btn-sm">Try again</button></div>`;
            el.querySelector("button").addEventListener("click", () => load(el));
        } finally {
            el.removeAttribute("aria-busy");
        }
    }

    // ---------- Dialog open/close buttons ----------
    document.addEventListener("click", (e) => {
        const opener = e.target.closest("[data-open]");
        if (opener) {
            closeMenus();
            document.querySelector(opener.dataset.open)?.showModal();
            return;
        }
        const closer = e.target.closest("[data-close]");
        if (closer) closer.closest("dialog")?.close();

        // Clicking outside an open menu closes it.
        document.querySelectorAll("details.menu[open]").forEach(d => { if (!d.contains(e.target)) d.open = false; });
    });

    document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeMenus(); });

    function closeMenus() {
        document.querySelectorAll("details.menu[open]").forEach(d => d.open = false);
    }

    // ---------- Show the technician fields only when the Technician role is chosen ----------
    document.querySelectorAll("[data-show-when-role]").forEach(box => {
        const form = box.closest("form");
        const sync = () => {
            const chosen = form.querySelector('input[name="Role"]:checked')?.value
                ?? form.querySelector('input[type=hidden][name="Role"]')?.value;
            box.hidden = chosen !== box.dataset.showWhenRole;
        };
        form.addEventListener("change", (e) => { if (e.target.name === "Role") sync(); });
        sync();
    });

    // ---------- AI triage on the New ticket page ----------
    document.querySelectorAll("[data-triage]").forEach(box => {
        const form = box.closest("form");
        const out = box.querySelector(".triage-result");
        const btn = box.querySelector("[data-triage-run]");

        btn.addEventListener("click", async () => {
            const body = new FormData();
            body.append("title", form.querySelector('[name="Title"]').value);
            body.append("description", form.querySelector('[name="Description"]').value);
            btn.disabled = true;
            out.hidden = false;
            out.innerHTML = '<p class="muted">Reading your description…</p>';
            try {
                const res = await fetch("/Tickets/Suggest", {
                    method: "POST", body, credentials: "same-origin",
                    headers: { ...AJAX, RequestVerificationToken: csrf() }
                });
                const data = await res.json();
                if (!res.ok || !data.ok) { out.innerHTML = ""; out.hidden = true; toast(data.message || "Couldn't get a suggestion.", "error"); return; }
                renderSuggestion(data);
            } catch {
                out.hidden = true;
                toast("Couldn't get a suggestion. You can still choose yourself.", "error");
            } finally {
                btn.disabled = false;
            }
        });

        function renderSuggestion(s) {
            // Built with textContent, never innerHTML, because the text comes from the AI.
            out.replaceChildren();
            const label = document.createElement("p");
            label.className = "triage-source";
            label.textContent = s.source === "ai" ? "AI suggestion (Claude)" : "Quick suggestion (keyword match, AI not configured)";
            out.append(label);

            const pick = document.createElement("p");
            const parts = [];
            if (s.categoryName) parts.push(`Category: ${s.categoryName}`);
            if (s.priority) parts.push(`Priority: ${s.priority}`);
            pick.innerHTML = "";
            const strong = document.createElement("strong");
            strong.textContent = parts.length ? parts.join(" · ") : "No clear match. Please choose yourself.";
            pick.append(strong);
            out.append(pick);

            if (s.reason) { const r = document.createElement("p"); r.className = "hint"; r.textContent = s.reason; out.append(r); }

            if (s.steps?.length) {
                const h = document.createElement("p");
                h.className = "triage-steps-title";
                h.textContent = "While you wait, you could try:";
                const ol = document.createElement("ol");
                s.steps.forEach(t => { const li = document.createElement("li"); li.textContent = t; ol.append(li); });
                out.append(h, ol);
            }

            if (s.categoryId || s.priority) {
                const apply = document.createElement("button");
                apply.type = "button";
                apply.className = "btn btn-primary btn-sm";
                apply.textContent = "Use this suggestion";
                apply.addEventListener("click", () => {
                    if (s.categoryId) form.querySelector('[name="CategoryId"]').value = String(s.categoryId);
                    if (s.priority) { const r = form.querySelector(`input[name="Priority"][value="${s.priority}"]`); if (r) r.checked = true; }
                    toast("Suggestion applied. Check it and submit when ready.", "success");
                });
                out.append(apply);
            }
        }
    });

    // ---------- Character counters on long fields (TKT-3) ----------
    function initCounters(root) {
        root.querySelectorAll("[data-count]").forEach(input => {
            const max = +input.dataset.count;
            const out = document.getElementById(input.getAttribute("aria-describedby")?.split(" ")[0] ?? "");
            if (!out || input.dataset.counted) return;
            input.dataset.counted = "1";
            const update = () => {
                const n = input.value.length;
                out.textContent = `${n.toLocaleString()} / ${max.toLocaleString()}`;
                out.classList.toggle("is-near", n > max * 0.9);
            };
            input.addEventListener("input", update);
            update();
        });
    }
    initCounters(document);

    // ---------- Light / dark switch (remembered in this browser) ----------
    const root = document.documentElement;
    function syncThemeButton() {
        const dark = root.dataset.theme === "dark";
        document.querySelectorAll("[data-theme-toggle]").forEach(b => {
            const label = dark ? "Switch to light mode" : "Switch to dark mode";
            b.setAttribute("aria-pressed", String(dark));
            b.setAttribute("aria-label", label);
            b.title = label;
        });
    }
    document.addEventListener("click", e => {
        if (!e.target.closest("[data-theme-toggle]")) return;
        const dark = root.dataset.theme !== "dark";
        if (dark) root.dataset.theme = "dark"; else delete root.dataset.theme;
        try { localStorage.setItem("abag-theme", dark ? "dark" : "light"); } catch { /* private mode: still switches for this page */ }
        syncThemeButton();
    });
    syncThemeButton();
})();

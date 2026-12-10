(() => {
    if (window.sharpPressQuickEdit) return;
    window.sharpPressQuickEdit = true;

    const tableOf = element => element.closest("table[data-quick-url]");
    const rowOf = id => document.querySelector(`tr[data-quick-item="${id}"]`);
    const formRowOf = id => document.querySelector(`tr[data-quick-row="${id}"]`);
    const state = new Map();

    const parse = html => {
        const template = document.createElement("template");
        template.innerHTML = `<table><tbody>${html.trim()}</tbody></table>`;
        return template.content.querySelector("tr");
    };

    const url = (table, handler, id) => {
        const params = new URLSearchParams({ handler, id: String(id) });
        if (table.dataset.quickListStatus) params.set("status", table.dataset.quickListStatus);
        return `${table.dataset.quickUrl}?${params}`;
    };

    const focusButton = id => {
        const button = rowOf(id)?.querySelector("[data-quick-edit]");
        if (!button) return;
        button.setAttribute("aria-expanded", "false");
        button.focus();
    };

    const close = (id, focus = true) => {
        formRowOf(id)?.remove();
        const row = rowOf(id);
        if (row) row.hidden = false;
        state.delete(id);
        if (focus) focusButton(id);
    };

    const announce = (table, text) => {
        let region = document.getElementById("sp-quick-edit-live");
        if (!region) {
            region = document.createElement("div");
            region.id = "sp-quick-edit-live";
            region.className = "visually-hidden";
            region.setAttribute("aria-live", "polite");
            document.body.append(region);
        }
        region.textContent = "";
        requestAnimationFrame(() => { region.textContent = text; });
    };

    const fields = formRow => {
        const body = new URLSearchParams();
        formRow.querySelectorAll("input, select, textarea").forEach(input => {
            if (!input.name || ((input.type === "checkbox" || input.type === "radio") && !input.checked)) return;
            body.append(input.name, input.value);
        });
        return body;
    };

    const showError = (formRow, text) => {
        const box = formRow.querySelector("[data-quick-error]");
        box.querySelector("p").textContent = text;
        box.hidden = false;
        box.focus?.();
    };

    const save = async (id, closeAfter) => {
        const formRow = formRowOf(id);
        if (!formRow) return;
        const table = tableOf(formRow);
        const current = state.get(id) ?? { busy: false, again: false };
        state.set(id, current);
        if (current.busy) {
            current.again = true;
            current.closeAfter = current.closeAfter || closeAfter;
            return;
        }
        current.busy = true;
        const status = formRow.querySelector("[data-quick-status]");
        status.textContent = table.dataset.quickSaving;
        let response;
        let text = "";
        try {
            response = await fetch(url(table, "QuickSave", id), { method: "POST", body: fields(formRow), credentials: "same-origin" });
            text = await response.text();
        } catch {
            response = null;
        }
        current.busy = false;
        if (!formRow.isConnected) return;

        if (response?.ok && text.includes("<tr")) {
            const fresh = parse(text);
            const row = rowOf(id);
            if (fresh && row) {
                fresh.hidden = true;
                row.replaceWith(fresh);
            }
            formRow.querySelector("[data-quick-error]").hidden = true;
            status.textContent = table.dataset.quickSaved;
            if (current.again) {
                current.again = false;
                const finish = current.closeAfter;
                current.closeAfter = false;
                save(id, finish || closeAfter);
                return;
            }
            if (closeAfter) {
                close(id);
                announce(table, table.dataset.quickChangesSaved);
            }
            return;
        }

        if (response?.status === 422 && text.includes("<tr")) {
            const error = parse(text)?.querySelector("[data-quick-error] p")?.textContent ?? table.dataset.quickFailed;
            showError(formRow, error);
            status.textContent = "";
            return;
        }

        showError(formRow, text && !text.includes("<") ? text : table.dataset.quickFailed);
        status.textContent = "";
    };

    let timer = null;
    const queue = (id, delay) => {
        clearTimeout(timer);
        timer = setTimeout(() => save(id, false), delay);
    };

    const open = async button => {
        const id = button.dataset.quickEdit;
        const table = tableOf(button);
        document.querySelectorAll("tr[data-quick-row]").forEach(other => close(other.dataset.quickRow, false));
        let response;
        let text = "";
        try {
            response = await fetch(url(table, "QuickEdit", id), { credentials: "same-origin" });
            text = await response.text();
        } catch {
            response = null;
        }
        if (!response?.ok || !text.includes("<tr")) {
            window.alert(text && !text.includes("<") ? text : table.dataset.quickFailed);
            return;
        }
        const row = rowOf(id);
        const formRow = parse(text);
        if (!row || !formRow) return;
        row.hidden = true;
        row.after(formRow);
        button.setAttribute("aria-expanded", "true");
        formRow.querySelector("[data-quick-title]")?.focus();
    };

    document.addEventListener("click", event => {
        const opener = event.target.closest("[data-quick-edit]");
        if (opener && tableOf(opener)) {
            event.preventDefault();
            open(opener);
            return;
        }
        const formRow = event.target.closest("tr[data-quick-row]");
        if (!formRow) return;
        const id = formRow.dataset.quickRow;
        if (event.target.closest("[data-quick-update]")) {
            clearTimeout(timer);
            save(id, true);
        } else if (event.target.closest("[data-quick-cancel]")) {
            clearTimeout(timer);
            close(id);
        }
    });

    document.addEventListener("keydown", event => {
        const formRow = event.target.closest?.("tr[data-quick-row]");
        if (!formRow) return;
        const id = formRow.dataset.quickRow;
        if (event.key === "Escape") {
            event.preventDefault();
            clearTimeout(timer);
            close(id);
        } else if (event.key === "Enter" && event.target.matches("input:not([type=checkbox])")) {
            event.preventDefault();
            clearTimeout(timer);
            save(id, true);
        }
    });

    document.addEventListener("change", event => {
        const formRow = event.target.closest("tr[data-quick-row]");
        if (formRow && event.target.matches("input[type=checkbox], select, input[type=datetime-local]")) queue(formRow.dataset.quickRow, 800);
    });

    document.addEventListener("focusout", event => {
        const formRow = event.target.closest("tr[data-quick-row]");
        if (formRow && event.target.matches("input[type=text], input[type=number], input:not([type])")) {
            if (event.target.value !== event.target.defaultValue) {
                event.target.defaultValue = event.target.value;
                queue(formRow.dataset.quickRow, 800);
            }
        }
    });
})();

(() => {
    const root = document.documentElement;
    const menuButton = () => document.querySelector("[data-menu-toggle]");

    const setMenu = open => {
        const button = menuButton();
        if (!button) return;
        document.body.classList.toggle("menu-open", open);
        button.setAttribute("aria-expanded", String(open));
    };

    const isDark = () => root.dataset.theme
        ? root.dataset.theme === "dark"
        : window.matchMedia("(prefers-color-scheme: dark)").matches;

    document.addEventListener("click", event => {
        if (event.target.closest("[data-menu-toggle]")) {
            setMenu(!document.body.classList.contains("menu-open"));
            return;
        }

        if (event.target.closest("[data-menu-close]")) {
            setMenu(false);
            return;
        }

        if (event.target.closest("[data-theme-toggle]")) {
            const theme = isDark() ? "light" : "dark";
            root.dataset.theme = theme;
            try {
                localStorage.setItem("theme", theme);
            } catch {
                return;
            }
        }
    });

    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && document.body.classList.contains("menu-open")) {
            setMenu(false);
            menuButton()?.focus();
        }
    });

    document.addEventListener("click", event => {
        const link = event.target.closest("a[data-tab]");
        if (!link || event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0) return;

        const name = link.dataset.tab;
        const panels = [...document.querySelectorAll("[data-tab-panel]")];
        if (!panels.some(panel => panel.dataset.tabPanel === name)) return;

        event.preventDefault();
        event.stopPropagation();
        panels.forEach(panel => { panel.hidden = panel.dataset.tabPanel !== name; });
        link.closest("nav").querySelectorAll("a[data-tab]").forEach(tab => {
            if (tab === link) tab.setAttribute("aria-current", "page");
            else tab.removeAttribute("aria-current");
        });

        document.querySelectorAll("form").forEach(form => {
            form.querySelectorAll("input[type=hidden][name=tab]").forEach(input => { input.value = name; });
            ["action", "hx-post"].forEach(attribute => {
                const value = form.getAttribute(attribute);
                if (!value) return;
                const url = new URL(value, location.href);
                if (!url.searchParams.has("tab")) return;
                url.searchParams.set("tab", name);
                form.setAttribute(attribute, url.pathname + url.search);
            });
        });

        history.replaceState(history.state, "", link.href);
    }, true);

    const notices = () => {
        const area = document.getElementById("admin-notices");
        if (!area) return;
        const header = document.querySelector("#admin-content > .page-header");
        if (header && area.previousElementSibling !== header) header.after(area);
        document.querySelectorAll("#admin-content .sp-notice:not(.inline)").forEach(notice => {
            if (notice.parentElement !== area) area.prepend(notice);
        });
        const seen = new Map();
        [...area.querySelectorAll(":scope > .sp-notice")].forEach((notice, index) => {
            const text = notice.querySelector("p")?.textContent.trim() ?? "";
            if (seen.has(text) || index >= 5) notice.remove();
            else seen.set(text, notice);
        });
        document.querySelectorAll(".sp-notice.is-dismissible").forEach(notice => {
            if (notice.querySelector(".sp-notice-dismiss")) return;
            const button = document.createElement("button");
            button.type = "button";
            button.className = "sp-notice-dismiss";
            button.setAttribute("aria-label", area.dataset.dismissLabel || "Dismiss this notice.");
            notice.append(button);
        });
    };

    const notify = message => {
        const area = document.getElementById("admin-notices");
        if (!area) return;
        const notice = document.createElement("div");
        notice.className = "sp-notice sp-notice-error is-dismissible";
        notice.setAttribute("role", "alert");
        notice.setAttribute("dir", "auto");
        const text = document.createElement("p");
        text.textContent = message;
        notice.append(text);
        area.prepend(notice);
        notices();
    };

    document.addEventListener("click", event => {
        const button = event.target.closest(".sp-notice-dismiss");
        if (!button) return;
        const notice = button.closest(".sp-notice");
        const next = notice.nextElementSibling?.querySelector(".sp-notice-dismiss") ?? document.getElementById("admin-content");
        const done = () => {
            notice.remove();
            if (next && next.id === "admin-content") next.setAttribute("tabindex", "-1");
            next?.focus({ preventScroll: true });
        };
        if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
            done();
            return;
        }
        notice.style.height = notice.offsetHeight + "px";
        notice.classList.add("is-leaving");
        requestAnimationFrame(() => { notice.style.height = "0px"; });
        setTimeout(done, 200);
    });

    document.addEventListener("htmx:afterSettle", () => {
        notices();
        const status = document.querySelector("[data-focus-on-swap]");
        if (status) status.focus();
    });

    document.addEventListener("htmx:afterRequest", event => {
        const header = event.detail.xhr?.getResponseHeader("HX-Notice");
        const container = document.getElementById("admin-notices");
        if (!header || !container) return;
        container.insertAdjacentHTML("afterbegin", decodeURIComponent(header));
        notices();
    });

    document.addEventListener("htmx:beforeRequest", () => setMenu(false));

    document.addEventListener("change", event => {
        const toggle = event.target.closest("[data-show-password]");
        if (!toggle) return;

        toggle.dataset.showPassword.split(" ").forEach(id => {
            const input = document.getElementById(id);
            if (input) input.type = toggle.checked ? "text" : "password";
        });
    });

    window.confirmAction = message => new Promise(resolve => {
        const dialog = document.getElementById("confirm-dialog");
        if (!dialog) {
            resolve(window.confirm(message));
            return;
        }
        dialog.querySelector("[data-confirm-message]").textContent = message;
        dialog.returnValue = "";
        dialog.addEventListener("close", () => resolve(dialog.returnValue === "confirm"), { once: true });
        dialog.showModal();
    });

    document.addEventListener("htmx:confirm", event => {
        const element = event.detail.elt;
        if (element?.tagName !== "BUTTON" || !element.dataset.confirm) return;
        event.preventDefault();
        window.confirmAction(element.dataset.confirm).then(ok => {
            if (ok) event.detail.issueRequest(true);
        });
    });

    document.addEventListener("click", event => {
        const details = event.target.closest(".sp-theme-details");
        if (details) {
            const dialog = document.getElementById(`sp-theme-dialog-${details.dataset.theme}`);
            if (!dialog) return;
            dialog.addEventListener("close", () => details.focus(), { once: true });
            dialog.showModal();
            return;
        }
        const close = event.target.closest("[data-theme-close]");
        if (close) close.closest("dialog").close();
    });

    document.addEventListener("submit", event => {
        const apply = event.submitter?.closest("[data-bulk-apply]");
        if (!apply) return;
        const form = event.target;
        const select = document.querySelector(`[data-bulk-select][form="${form.id}"]`);
        const any = form.querySelector("input[name=ids]:checked");
        if (!select?.value || !any) {
            event.preventDefault();
            event.stopImmediatePropagation();
            const area = document.getElementById("admin-notices");
            const message = !any ? area?.dataset.nothingSelected : area?.dataset.chooseAction;
            if (message) notify(message);
        }
    }, true);

    document.addEventListener("submit", async event => {
        const form = event.target;
        const submitter = event.submitter;
        const message = submitter?.dataset.confirm ?? form.dataset.confirm;
        if (!message || form.dataset.confirmed === "true") return;

        event.preventDefault();
        event.stopPropagation();
        if (!await window.confirmAction(message)) return;

        form.dataset.confirmed = "true";
        form.requestSubmit(submitter);
        delete form.dataset.confirmed;
    }, true);

    const syncSelectAll = form => {
        const boxes = [...form.querySelectorAll("input[name=ids]")];
        const checked = boxes.filter(box => box.checked).length;
        form.querySelectorAll("[data-select-all]").forEach(all => {
            all.checked = boxes.length > 0 && checked === boxes.length;
            all.indeterminate = checked > 0 && checked < boxes.length;
        });
    };

    document.addEventListener("change", event => {
        const all = event.target.closest("[data-select-all]");
        if (all) {
            const form = all.closest("form");
            form.querySelectorAll("input[name=ids]").forEach(box => { box.checked = all.checked; });
            syncSelectAll(form);
            return;
        }
        const box = event.target.closest("input[name=ids]");
        if (box) {
            syncSelectAll(box.closest("form"));
            return;
        }
        const select = event.target.closest("[data-bulk-select]");
        if (select) {
            const confirm = select.selectedOptions[0]?.dataset.confirm;
            document.querySelectorAll(`[data-bulk-select][form="${select.getAttribute("form")}"]`).forEach(other => { if (other !== select) other.value = select.value; });
            document.querySelectorAll(`[data-bulk-apply][form="${select.getAttribute("form")}"]`).forEach(button => {
                if (confirm) button.dataset.confirm = confirm;
                else delete button.dataset.confirm;
            });
            return;
        }
        const toggle = event.target.closest("[data-column-toggle]");
        if (toggle) {
            document.querySelectorAll(`[data-column="${CSS.escape(toggle.dataset.columnToggle)}"]`).forEach(cell => { cell.hidden = !toggle.checked; });
        }
    });

    document.addEventListener("change", event => {
        const mode = event.target.closest('input[name="Input.HomeMode"]');
        if (!mode) return;
        const form = mode.closest("form");
        const chosen = form.querySelector('input[name="Input.HomeMode"]:checked')?.value;
        const pageSelect = form.querySelector('[name="Input.HomePageSlug"]');
        const path = form.querySelector('[name="Input.HomePath"]');
        if (pageSelect) pageSelect.disabled = chosen !== "page";
        if (path) path.disabled = chosen !== "path";
    });

    document.addEventListener("change", event => {
        const jump = event.target.closest(".sp-page-jump input[name=paged]");
        if (jump) jump.form.requestSubmit();
    });

    document.addEventListener("click", event => {
        const remove = event.target.closest("[data-sp-bulk-remove]");
        if (!remove) return;
        const panel = remove.closest(".sp-bulk-edit");
        remove.closest("li").remove();
        if (panel && !panel.querySelector("input[name=ids]")) panel.querySelector("button[type=submit]").disabled = true;
    });

    const page = () => {
        notices();
        const autofocus = document.querySelector("[data-sp-autofocus]");
        if (autofocus && !autofocus.dataset.ready) {
            autofocus.dataset.ready = "true";
            autofocus.focus();
        }
        const previewForm = document.querySelector("[data-preview-form]");
        if (previewForm && !previewForm.dataset.ready) {
            previewForm.dataset.ready = "true";
            const frame = document.getElementById(previewForm.dataset.previewFrame);
            let timer = 0;
            const refresh = async () => {
                const response = await fetch(previewForm.dataset.previewUrl, { method: "POST", body: new FormData(previewForm) });
                if (response.ok && frame) frame.contentWindow.location.reload();
            };
            const schedule = () => {
                clearTimeout(timer);
                timer = setTimeout(refresh, 350);
            };
            previewForm.addEventListener("input", schedule);
            previewForm.addEventListener("change", schedule);
        }

    };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();

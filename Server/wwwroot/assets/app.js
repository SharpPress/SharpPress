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
            if (notice.parentElement !== area) area.append(notice);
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

    document.addEventListener("submit", event => {
        const apply = event.submitter?.closest("[data-bulk-apply]");
        if (!apply) return;
        const form = event.target;
        const select = document.querySelector(`[data-bulk-select][form="${form.id}"]`);
        const any = form.querySelector("input[name=ids]:checked");
        if (!select?.value || !any) {
            event.preventDefault();
            event.stopImmediatePropagation();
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
        const jump = event.target.closest(".sp-page-jump input[name=paged]");
        if (jump) jump.form.requestSubmit();
    });

    const page = () => {
        notices();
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

        const menuEditor = document.querySelector("[data-menu-editor]");
        if (menuEditor && !menuEditor.dataset.ready) {
            menuEditor.dataset.ready = "true";
            const rows = menuEditor.querySelector("[data-menu-rows]");
            const empty = menuEditor.querySelector("[data-menu-empty]");
            const template = menuEditor.querySelector("[data-menu-template]");
            const suggest = menuEditor.querySelector("[data-menu-suggest]");
            const sync = () => {
                [...rows.children].forEach((row, index) => {
                    const level = row.querySelector("[data-menu-level]");
                    if (index === 0) level.value = "top";
                    row.classList.toggle("is-child", level.value === "child");
                });
                empty.hidden = rows.children.length > 0;
            };

            menuEditor.addEventListener("click", event => {
                const row = event.target.closest(".menu-row");
                if (event.target.closest("[data-menu-add]")) {
                    const item = template.content.firstElementChild.cloneNode(true);
                    const option = suggest.selectedOptions[0];
                    if (option && option.value) {
                        item.querySelector("[name=label]").value = option.dataset.label;
                        item.querySelector("[name=url]").value = option.value;
                    }
                    rows.append(item);
                    item.querySelector("[name=label]").focus();
                } else if (row && event.target.closest("[data-menu-remove]")) {
                    row.remove();
                } else if (row && event.target.closest("[data-menu-move]")) {
                    if (event.target.closest("[data-menu-move]").dataset.menuMove === "up" && row.previousElementSibling) {
                        row.previousElementSibling.before(row);
                    } else if (row.nextElementSibling) {
                        row.nextElementSibling.after(row);
                    }
                    event.target.closest("button").focus();
                } else {
                    return;
                }
                sync();
            });
            menuEditor.addEventListener("change", event => {
                if (event.target.closest("[data-menu-level]")) sync();
            });
            sync();
        }
    };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", page);
    else page();
    document.addEventListener("sp:page", page);
})();

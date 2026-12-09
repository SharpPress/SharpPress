(() => {
    const root = document.documentElement;
    const body = document.body;
    const menuButton = document.querySelector("[data-menu-toggle]");

    const setMenu = open => {
        if (!menuButton) return;
        body.classList.toggle("menu-open", open);
        menuButton.setAttribute("aria-expanded", String(open));
    };

    const isDark = () => root.dataset.theme
        ? root.dataset.theme === "dark"
        : window.matchMedia("(prefers-color-scheme: dark)").matches;

    document.addEventListener("click", event => {
        if (event.target.closest("[data-menu-toggle]")) {
            setMenu(!body.classList.contains("menu-open"));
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
        if (event.key === "Escape" && body.classList.contains("menu-open")) {
            setMenu(false);
            menuButton.focus();
        }
    });

    document.addEventListener("htmx:afterSettle", () => {
        const status = document.querySelector("[data-focus-on-swap]");
        if (status) status.focus();
    });

    document.addEventListener("change", event => {
        const toggle = event.target.closest("[data-show-password]");
        if (!toggle) return;

        toggle.dataset.showPassword.split(" ").forEach(id => {
            const input = document.getElementById(id);
            if (input) input.type = toggle.checked ? "text" : "password";
        });
    });

    const previewForm = document.querySelector("[data-preview-form]");
    if (previewForm) {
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
    if (menuEditor) {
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

    const dialog = document.getElementById("confirm-dialog");
    if (!dialog) return;

    window.confirmAction = message => new Promise(resolve => {
        dialog.querySelector("[data-confirm-message]").textContent = message;
        dialog.returnValue = "";
        dialog.addEventListener("close", () => resolve(dialog.returnValue === "confirm"), { once: true });
        dialog.showModal();
    });

    document.addEventListener("submit", async event => {
        const form = event.target;
        const submitter = event.submitter;
        const message = submitter?.dataset.confirm ?? form.dataset.confirm;
        if (!message || form.dataset.confirmed === "true") return;

        event.preventDefault();
        if (!await window.confirmAction(message)) return;

        form.dataset.confirmed = "true";
        form.requestSubmit(submitter);
        delete form.dataset.confirmed;
    });
})();

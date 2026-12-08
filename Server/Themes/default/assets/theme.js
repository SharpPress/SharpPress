(() => {
    const root = document.documentElement;
    root.classList.add("js");

    const toggle = document.querySelector("[data-menu-button]");
    const menu = document.getElementById("site-menu");

    const setMenu = open => {
        if (!toggle || !menu) return;
        toggle.setAttribute("aria-expanded", open ? "true" : "false");
        menu.classList.toggle("is-open", open);
        document.body.classList.toggle("menu-open", open);
    };

    if (toggle && menu) {
        toggle.addEventListener("click", event => {
            event.preventDefault();
            setMenu(toggle.getAttribute("aria-expanded") !== "true");
        });
        menu.querySelectorAll("[data-menu-close]").forEach(button => button.addEventListener("click", event => {
            event.preventDefault();
            setMenu(false);
            toggle.focus();
        }));
    }

    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        if (toggle && toggle.getAttribute("aria-expanded") === "true") {
            setMenu(false);
            toggle.focus();
        }
        const open = document.activeElement && document.activeElement.closest(".has-children");
        if (open) open.querySelector("a")?.focus();
    });

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-theme-toggle]");
        if (!button) return;
        const dark = root.dataset.theme ? root.dataset.theme === "dark" : matchMedia("(prefers-color-scheme: dark)").matches;
        root.dataset.theme = dark ? "light" : "dark";
        try { localStorage.setItem("theme", root.dataset.theme); } catch { return; }
    });

    document.addEventListener("change", event => {
        const box = event.target.closest("[data-show-password]");
        if (!box) return;
        box.dataset.showPassword.split(" ").forEach(id => {
            const input = document.getElementById(id);
            if (input) input.type = box.checked ? "text" : "password";
        });
    });

    document.querySelectorAll("[data-share-copy]").forEach(button => {
        if (!navigator.clipboard) { button.hidden = true; return; }
        button.hidden = false;
        button.addEventListener("click", () => {
            navigator.clipboard.writeText(button.dataset.shareCopy).then(() => {
                const label = button.querySelector("[data-label]");
                if (!label) return;
                const original = label.textContent;
                label.textContent = button.dataset.copied || original;
                setTimeout(() => { label.textContent = original; }, 2000);
            });
        });
    });
})();

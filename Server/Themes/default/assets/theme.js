(() => {
    const root = document.documentElement;
    root.classList.add("js");

    const parts = () => ({ toggle: document.querySelector("[data-menu-button]"), menu: document.getElementById("site-menu") });

    const setMenu = open => {
        const { toggle, menu } = parts();
        if (!toggle || !menu) return;
        toggle.setAttribute("aria-expanded", open ? "true" : "false");
        menu.classList.toggle("is-open", open);
        document.body.classList.toggle("menu-open", open);
    };

    document.addEventListener("click", event => {
        if (event.target.closest("[data-menu-button]")) {
            event.preventDefault();
            setMenu(parts().toggle.getAttribute("aria-expanded") !== "true");
            return;
        }

        if (event.target.closest("#site-menu [data-menu-close]")) {
            event.preventDefault();
            setMenu(false);
            parts().toggle?.focus();
            return;
        }

        const button = event.target.closest("[data-theme-toggle]");
        if (!button) return;
        const dark = root.dataset.theme ? root.dataset.theme === "dark" : matchMedia("(prefers-color-scheme: dark)").matches;
        root.dataset.theme = dark ? "light" : "dark";
        try { localStorage.setItem("theme", root.dataset.theme); } catch { return; }
    });

    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        const { toggle } = parts();
        if (toggle && toggle.getAttribute("aria-expanded") === "true") {
            setMenu(false);
            toggle.focus();
        }
        const open = document.activeElement && document.activeElement.closest(".has-children");
        if (open) open.querySelector("a")?.focus();
    });

    const fit = event => {
        const item = event.target.closest && event.target.closest(".site-nav .has-children");
        if (!item || item.contains(event.relatedTarget)) return;
        const sub = item.querySelector(":scope > .sub-menu");
        if (!sub) return;
        sub.classList.remove("is-flipped");
        requestAnimationFrame(() => {
            const box = sub.getBoundingClientRect();
            if (!box.width) return;
            const width = document.documentElement.clientWidth;
            if (box.right > width || box.left < 0) sub.classList.add("is-flipped");
        });
    };

    document.addEventListener("mouseover", fit);
    document.addEventListener("focusin", fit);

    document.addEventListener("change", event => {
        const box = event.target.closest("[data-show-password]");
        if (!box) return;
        box.dataset.showPassword.split(" ").forEach(id => {
            const input = document.getElementById(id);
            if (input) input.type = box.checked ? "text" : "password";
        });
    });

    const page = () => {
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
    };

    page();
    document.addEventListener("sp:page", page);
})();

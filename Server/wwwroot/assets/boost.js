(() => {
    if (window.sharpPressBoost) return;
    window.sharpPressBoost = true;

    const native = element => {
        if (!element) return false;
        const target = element.getAttribute("target");
        if (target && target !== "_self") return true;
        return element.tagName === "FORM" && !["get", "post"].includes((element.getAttribute("method") || "get").toLowerCase());
    };

    document.addEventListener("click", event => {
        if (native(event.target.closest?.("a[href]"))) event.stopPropagation();
    }, true);

    document.addEventListener("submit", event => {
        if (native(event.target)) event.stopPropagation();
    }, true);

    document.addEventListener("htmx:confirm", event => {
        const verb = (event.detail.verb || "").toLowerCase();
        if (verb && verb !== "get" && verb !== "post") event.preventDefault();
    });

    const boosted = detail => Boolean(detail.boosted || detail.requestConfig?.boosted);
    const isHtml = xhr => (xhr.getResponseHeader("Content-Type") || "").includes("text/html");

    const hoist = (selector, key, make) => {
        const known = new Set([...document.head.querySelectorAll(selector)].map(element => element.getAttribute(key)));
        return element => {
            const value = element.getAttribute(key);
            if (!value || known.has(value)) return;
            known.add(value);
            document.head.append(make(element));
        };
    };

    document.addEventListener("htmx:beforeSwap", event => {
        const detail = event.detail;
        if (!boosted(detail)) return;

        if (detail.xhr.status >= 400 && isHtml(detail.xhr)) {
            detail.shouldSwap = true;
            detail.isError = false;
        }
        if (!detail.shouldSwap || typeof detail.serverResponse !== "string") return;

        const page = document.createElement("template");
        page.innerHTML = detail.serverResponse;
        const head = page.content.querySelector("[data-boost-head]");
        if (!head) return;

        const addStyle = hoist("link[rel=stylesheet]", "href", element => element.cloneNode());
        const addScript = hoist("script[src]", "src", element => {
            const script = document.createElement("script");
            script.src = element.getAttribute("src");
            return script;
        });
        head.querySelectorAll("link[rel=stylesheet]").forEach(addStyle);
        head.querySelectorAll("script[src]").forEach(addScript);
        head.remove();
        detail.serverResponse = page.innerHTML;
    });

    document.addEventListener("sp:shell", event => {
        const shell = event.detail || {};
        const root = document.documentElement;
        if (shell.lang) root.lang = shell.lang;
        if (shell.dir) root.dir = shell.dir;
        if (typeof shell.bodyClass === "string") document.body.className = shell.bodyClass;
    });

    const busy = new Map();

    const clicked = detail => {
        const submitter = detail.requestConfig?.triggeringEvent?.submitter;
        if (submitter) return submitter;
        const elt = detail.elt;
        if (elt?.tagName === "FORM") return elt.querySelector("button[type=submit], button:not([type])");
        return elt?.closest?.("a, button") ?? null;
    };

    window.sharpPressBusy = (element, on) => {
        const root = document.documentElement;
        const key = element || root;
        const count = (busy.get(key) || 0) + (on ? 1 : -1);
        if (count > 0) busy.set(key, count); else busy.delete(key);
        if (element) {
            if (busy.has(element)) {
                element.setAttribute("data-loading", "");
                element.setAttribute("aria-busy", "true");
                if (element.dataset.busyText && element.dataset.idleText === undefined) {
                    element.dataset.idleText = element.textContent;
                    element.textContent = element.dataset.busyText;
                }
            } else {
                element.removeAttribute("data-loading");
                element.removeAttribute("aria-busy");
                if (element.dataset.idleText !== undefined) {
                    element.textContent = element.dataset.idleText;
                    delete element.dataset.idleText;
                }
            }
        }
        root.classList.toggle("is-loading", busy.size > 0);
    };

    document.addEventListener("htmx:beforeRequest", event => {
        const element = clicked(event.detail);
        event.detail.spBusy = element;
        window.sharpPressBusy(element, true);
    });

    const done = event => {
        if (!("spBusy" in event.detail)) return;
        const element = event.detail.spBusy;
        delete event.detail.spBusy;
        window.sharpPressBusy(element, false);
    };
    document.addEventListener("htmx:afterRequest", done);
    document.addEventListener("htmx:sendError", done);
    document.addEventListener("htmx:timeout", done);

    window.addEventListener("beforeunload", () => document.documentElement.classList.add("is-loading"));
    window.addEventListener("pageshow", () => document.documentElement.classList.toggle("is-loading", busy.size > 0));

    document.addEventListener("htmx:beforeOnLoad", event => {
        if (event.detail.xhr?.getResponseHeader("HX-Redirect")) document.documentElement.classList.add("is-loading");
    });

    document.addEventListener("htmx:afterSettle", event => {
        if (boosted(event.detail)) document.dispatchEvent(new CustomEvent("sp:page"));
    });
})();

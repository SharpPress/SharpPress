(() => {
    if (window.sharpPressMedia) return;

    const modal = () => document.getElementById("sp-media-modal");
    const body = () => modal()?.querySelector("[data-media-body]");
    const chooseButton = () => modal()?.querySelector("[data-media-choose]");
    const words = (kind, word) => modal()?.dataset[`${kind}${word[0].toUpperCase()}${word.slice(1)}`] ?? word;
    const kindOf = value => ["image", "video", "audio", "file"].includes(value) ? value : "image";
    const tabKey = "sp-media-tab";

    let current = null;

    const rememberTab = tab => {
        try {
            localStorage.setItem(tabKey, tab);
        } catch {
            return;
        }
    };

    const savedTab = () => {
        try {
            return localStorage.getItem(tabKey);
        } catch {
            return null;
        }
    };

    const selectedTile = () => body()?.querySelector(".sp-media-tile[aria-selected=true]");

    const showTab = tab => {
        const root = body();
        if (!root) return;
        root.querySelectorAll("[data-media-tab]").forEach(button => button.setAttribute("aria-selected", String(button.dataset.mediaTab === tab)));
        root.querySelectorAll("[data-media-panel]").forEach(panel => { panel.hidden = panel.dataset.mediaPanel !== tab; });
    };

    const showDetails = () => {
        const root = body();
        if (!root) return;
        const tile = selectedTile();
        const details = root.querySelector("[data-media-details]");
        chooseButton().disabled = !tile;
        if (!details) return;
        details.hidden = !tile;
        if (!tile) return;
        const preview = details.querySelector("[data-media-detail-preview]");
        preview.replaceChildren();
        if (tile.dataset.kind === "image") {
            const image = document.createElement("img");
            image.src = tile.dataset.preview;
            image.alt = "";
            preview.append(image);
        }
        details.querySelector("[data-media-detail-name]").textContent = tile.dataset.name;
        details.querySelector("[data-media-detail-meta]").textContent = [tile.dataset.date, tile.dataset.size, tile.dataset.dimensions].filter(Boolean).join(" · ");
        const alt = details.querySelector("[data-media-alt-input]");
        alt.value = tile.dataset.alt ?? "";
        alt.dataset.id = tile.dataset.id;
        details.querySelector("[data-media-url]").value = tile.dataset.url;
    };

    const select = tile => {
        body()?.querySelectorAll(".sp-media-tile").forEach(other => other.setAttribute("aria-selected", String(other === tile)));
        showDetails();
    };

    const fill = (html, tab) => {
        const root = body();
        root.innerHTML = html;
        const picker = root.querySelector("[data-media-picker-body]");
        const remembered = savedTab();
        const start = tab ?? (picker?.dataset.empty === "true" ? "upload" : remembered === "upload" ? "upload" : "library");
        showTab(start);
        showDetails();
        selectedTile()?.scrollIntoView({ block: "nearest" });
    };

    const load = async (params, tab) => {
        const kind = current?.type ?? "image";
        const query = new URLSearchParams({ handler: "Picker", type: kind, ...params });
        try {
            const response = await fetch(`${modal().dataset.base ?? ""}/admin/media?${query}`, { headers: { "X-Media-Picker": "true" } });
            if (!response.ok) throw new Error(String(response.status));
            return await response.text();
        } catch {
            const failed = document.createElement("p");
            failed.className = "sp-notice sp-notice-error inline";
            failed.textContent = modal().dataset.loadfailed;
            body().replaceChildren(failed);
            return null;
        }
    };

    const open = options => {
        const dialog = modal();
        if (!dialog) return;
        current = { type: kindOf(options.type), onSelect: options.onSelect, opener: document.activeElement };
        dialog.querySelector("#sp-media-title").textContent = words(current.type, "title");
        chooseButton().textContent = words(current.type, "choose");
        chooseButton().disabled = true;
        body().replaceChildren();
        body().setAttribute("aria-busy", "true");
        dialog.showModal();
        load({}).then(html => {
            body().removeAttribute("aria-busy");
            if (html != null) fill(html);
        });
    };

    const close = () => {
        const dialog = modal();
        if (dialog?.open) dialog.close();
    };

    const finish = () => {
        const tile = selectedTile();
        if (!tile || !current) return;
        const choice = { id: Number(tile.dataset.id), url: tile.dataset.url, alt: tile.dataset.alt ?? "", type: tile.dataset.kind, name: tile.dataset.name };
        const handler = current.onSelect;
        close();
        handler?.(choice);
    };

    const upload = files => {
        const form = body()?.querySelector("[data-media-upload]");
        if (!form || !files.length) return;
        const data = new FormData();
        data.append("__RequestVerificationToken", form.querySelector("input[name=__RequestVerificationToken]").value);
        [...files].forEach(file => data.append("files", file));
        const progress = form.querySelector("[data-media-progress]");
        progress.hidden = false;
        progress.value = 0;
        form.classList.add("is-uploading");
        const request = new XMLHttpRequest();
        request.open("POST", form.action);
        request.setRequestHeader("X-Media-Picker", "true");
        request.upload.addEventListener("progress", event => {
            if (event.lengthComputable) progress.value = Math.round(event.loaded / event.total * 100);
        });
        request.addEventListener("load", () => {
            if (request.status >= 200 && request.status < 300) {
                fill(request.responseText, "library");
            } else {
                form.classList.remove("is-uploading");
                progress.hidden = true;
            }
        });
        request.addEventListener("error", () => {
            form.classList.remove("is-uploading");
            progress.hidden = true;
        });
        request.send(data);
    };

    let searchTimer = 0;

    document.addEventListener("click", event => {
        const dialog = modal();
        if (!dialog || !dialog.open) return;
        if (event.target === dialog || event.target.closest("[data-media-close]")) {
            close();
            return;
        }
        const tab = event.target.closest("[data-media-tab]");
        if (tab) {
            showTab(tab.dataset.mediaTab);
            rememberTab(tab.dataset.mediaTab);
            return;
        }
        const tile = event.target.closest(".sp-media-tile");
        if (tile) {
            select(tile);
            return;
        }
        if (event.target.closest("[data-media-choose]")) {
            finish();
            return;
        }
        const more = event.target.closest("[data-media-more]");
        if (more) {
            const picker = body().querySelector("[data-media-picker-body]");
            const page = Number(picker.dataset.page) + 1;
            more.disabled = true;
            load({ q: picker.dataset.query, page: String(page) }).then(html => {
                if (html == null) return;
                const holder = document.createElement("div");
                holder.innerHTML = html;
                const fresh = holder.querySelector("[data-media-picker-body]");
                const known = new Set([...body().querySelectorAll(".sp-media-tile")].map(item => item.dataset.id));
                fresh.querySelectorAll(".sp-media-tile").forEach(item => {
                    if (!known.has(item.dataset.id)) body().querySelector("[data-media-grid]").append(item);
                });
                picker.dataset.page = String(page);
                const next = fresh.querySelector("[data-media-more]");
                if (next) more.disabled = false;
                else more.remove();
            });
        }
    });

    document.addEventListener("dblclick", event => {
        if (event.target.closest("#sp-media-modal .sp-media-tile")) finish();
    });

    document.addEventListener("input", event => {
        const search = event.target.closest("#sp-media-modal [data-media-search]");
        if (!search) return;
        clearTimeout(searchTimer);
        searchTimer = setTimeout(() => {
            load({ q: search.value }).then(html => {
                if (html == null) return;
                fill(html, "library");
                const box = body().querySelector("[data-media-search]");
                box.focus();
                box.setSelectionRange(box.value.length, box.value.length);
            });
        }, 300);
    });

    document.addEventListener("change", event => {
        const files = event.target.closest("#sp-media-modal [data-media-files]");
        if (files) {
            upload(files.files);
            return;
        }
        const alt = event.target.closest("#sp-media-modal [data-media-alt-input]");
        if (alt) {
            const token = body().querySelector("input[name=__RequestVerificationToken]")?.value ?? "";
            const data = new URLSearchParams({ id: alt.dataset.id, altText: alt.value, __RequestVerificationToken: token });
            fetch(`${modal().dataset.base ?? ""}/admin/media?handler=UpdateAltText`, { method: "POST", body: data, headers: { "X-Media-Picker": "true" } });
            const tile = body().querySelector(`.sp-media-tile[data-id="${alt.dataset.id}"]`);
            if (tile) tile.dataset.alt = alt.value;
        }
    });

    ["dragenter", "dragover"].forEach(name => document.addEventListener(name, event => {
        const zone = event.target.closest?.("#sp-media-modal [data-media-upload]");
        if (!zone) return;
        event.preventDefault();
        zone.classList.add("is-dragging");
    }));

    document.addEventListener("dragleave", event => {
        event.target.closest?.("#sp-media-modal [data-media-upload]")?.classList.remove("is-dragging");
    });

    document.addEventListener("drop", event => {
        const zone = event.target.closest?.("#sp-media-modal [data-media-upload]");
        if (!zone) return;
        event.preventDefault();
        zone.classList.remove("is-dragging");
        upload(event.dataTransfer.files);
    });

    document.addEventListener("keydown", event => {
        const tile = event.target.closest?.("#sp-media-modal .sp-media-tile");
        if (tile && event.key === "Enter" && tile.getAttribute("aria-selected") === "true") {
            event.preventDefault();
            finish();
        }
    });

    document.addEventListener("close", event => {
        if (event.target.id !== "sp-media-modal") return;
        const opener = current?.opener;
        current = null;
        if (opener && document.contains(opener)) opener.focus();
    }, true);

    const fileName = url => decodeURIComponent((url.split(/[?#]/)[0].split("/").pop()) || url);

    const button = (text, action, extra) => {
        const element = document.createElement("button");
        element.type = "button";
        element.className = extra ?? "btn";
        element.dataset[action] = "";
        element.textContent = text;
        return element;
    };

    const render = input => {
        const field = input.closest("[data-media-field]");
        const kind = kindOf(input.dataset.mediaPicker);
        const value = input.value.trim();
        const dialog = modal();
        field.querySelector("[data-media-preview]")?.remove();
        field.querySelector(".sp-media-actions")?.remove();

        if (value) {
            const preview = document.createElement("div");
            preview.className = "sp-media-preview";
            preview.dataset.mediaPreview = "";
            if (kind === "image") {
                const open = document.createElement("button");
                open.type = "button";
                open.className = "sp-media-thumb";
                open.dataset.mediaOpen = "";
                open.setAttribute("aria-label", words(kind, "change"));
                const image = document.createElement("img");
                image.src = value;
                image.alt = "";
                open.append(image);
                preview.append(open);
            } else if (kind === "video" || kind === "audio") {
                const player = document.createElement(kind);
                player.src = value;
                player.controls = true;
                player.preload = "metadata";
                preview.append(player);
            } else {
                const name = document.createElement("span");
                name.className = "sp-media-file";
                name.dir = "auto";
                name.textContent = fileName(value);
                preview.append(name);
            }
            field.prepend(preview);
        }

        const actions = document.createElement("div");
        actions.className = "sp-media-actions";
        if (value) {
            actions.append(button(dialog.dataset.remove, "mediaRemove"), button(words(kind, "change"), "mediaOpen"));
        } else {
            actions.append(button(words(kind, "select"), "mediaOpen"));
        }
        if (input.dataset.mediaDefault && input.dataset.mediaDefault !== value) {
            actions.append(button(dialog.dataset.default, "mediaDefault"));
        }
        if (!field.classList.contains("is-address")) {
            actions.append(button(dialog.dataset.address, "mediaAddress", "link-button"));
        }
        input.before(actions);
    };

    const setValue = (input, value) => {
        input.value = value;
        input.dispatchEvent(new Event("input", { bubbles: true }));
        input.dispatchEvent(new Event("change", { bubbles: true }));
        render(input);
    };

    const altTarget = input => {
        const name = input.dataset.mediaAlt;
        if (!name) return null;
        const scope = input.closest("tr, fieldset, form") ?? document;
        return scope.querySelector(`[name="${CSS.escape(name)}"]`) ?? document.querySelector(name.startsWith("#") ? name : `#${CSS.escape(name)}`);
    };

    const enhance = () => {
        if (!modal()) return;
        document.querySelectorAll("input[data-media-picker]").forEach(input => {
            if (input.dataset.mediaReady) return;
            input.dataset.mediaReady = "true";
            let field = input.closest("[data-media-field]");
            if (!field) {
                field = document.createElement("div");
                field.className = "sp-media-field";
                field.dataset.mediaField = "";
                input.before(field);
                field.append(input);
            }
            field.classList.add("is-ready");
            render(input);
        });
    };

    document.addEventListener("click", event => {
        const field = event.target.closest("[data-media-field]");
        if (!field) return;
        const input = field.querySelector("input[data-media-picker]");
        if (event.target.closest("[data-media-open]")) {
            open({
                type: input.dataset.mediaPicker,
                onSelect: choice => {
                    setValue(input, choice.url);
                    const alt = altTarget(input);
                    if (alt && choice.alt && !alt.value) alt.value = choice.alt;
                    input.dispatchEvent(new CustomEvent("sp:media-select", { bubbles: true, detail: choice }));
                    field.querySelector("[data-media-open]")?.focus();
                }
            });
        } else if (event.target.closest("[data-media-remove]")) {
            setValue(input, "");
            field.querySelector("[data-media-open]")?.focus();
        } else if (event.target.closest("[data-media-default]")) {
            setValue(input, input.dataset.mediaDefault);
        } else if (event.target.closest("[data-media-address]")) {
            field.classList.add("is-address");
            render(input);
            input.focus();
        }
    });

    document.addEventListener("change", event => {
        const input = event.target.closest?.("input[data-media-picker]");
        if (input && input.dataset.mediaReady && event.isTrusted) render(input);
    });

    window.sharpPressMedia = { open, enhance };
    enhance();
    document.addEventListener("sp:page", enhance);
    document.addEventListener("htmx:afterSettle", enhance);
})();

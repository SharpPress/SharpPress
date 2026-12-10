(() => {
    if (window.sharpPressMenus) return;
    window.sharpPressMenus = true;

    const maxDepth = 2;
    const step = 24;
    let dragged = null;

    const tree = () => document.getElementById("sp-menu-tree");
    const editor = () => document.querySelector("[data-sp-menu-editor]");
    const itemsOf = () => tree() ? [...tree().querySelectorAll(":scope > .sp-menu-item")] : [];
    const depthOf = item => Number(item.dataset.depth);
    const labelOf = item => item.querySelector('input[name="label"]').value.trim();
    const rtl = () => getComputedStyle(document.documentElement).direction === "rtl";

    const blockOf = item => {
        const block = [item];
        let next = item.nextElementSibling;
        while (next && next.classList.contains("sp-menu-item") && depthOf(next) > depthOf(item)) {
            block.push(next);
            next = next.nextElementSibling;
        }
        return block;
    };

    const setDepth = (item, depth) => {
        item.dataset.depth = String(depth);
        item.querySelector('input[name="depth"]').value = String(depth);
    };

    const normalize = () => {
        let previous = -1;
        itemsOf().forEach(item => {
            const depth = Math.min(Math.max(depthOf(item), 0), maxDepth, previous + 1);
            setDepth(item, depth);
            previous = depth;
        });
        editor().querySelector("[data-sp-menu-empty]").hidden = itemsOf().length > 0;
    };

    const refreshLabels = item => {
        const name = labelOf(item);
        const data = tree().dataset;
        const texts = { up: data.ariaUp, down: data.ariaDown, indent: data.ariaIndent, outdent: data.ariaOutdent, remove: data.ariaRemove };
        item.querySelectorAll("[data-sp-menu-action]").forEach(button => {
            button.setAttribute("aria-label", texts[button.dataset.spMenuAction].replace("{name}", name));
        });
    };

    const announce = text => {
        const live = editor().querySelector("[data-sp-menu-live]");
        live.textContent = "";
        requestAnimationFrame(() => { live.textContent = text; });
    };

    const announceAdded = count => {
        const data = tree().dataset;
        announce(count === 1 ? data.addedOne : data.addedOther.replace("{count}", String(count)));
    };

    const insertBlock = (block, anchor) => block.forEach(element => tree().insertBefore(element, anchor));

    const moveUp = item => {
        const depth = depthOf(item);
        let previous = item.previousElementSibling;
        while (previous && depthOf(previous) > depth) previous = previous.previousElementSibling;
        if (!previous || depthOf(previous) < depth) return false;
        insertBlock(blockOf(item), previous);
        return true;
    };

    const moveDown = item => {
        const depth = depthOf(item);
        const block = blockOf(item);
        const next = block[block.length - 1].nextElementSibling;
        if (!next || depthOf(next) !== depth) return false;
        insertBlock(blockOf(next), item);
        return true;
    };

    const indent = item => {
        const depth = depthOf(item);
        const previous = item.previousElementSibling;
        const block = blockOf(item);
        const deepest = Math.max(...block.map(depthOf));
        if (!previous || depthOf(previous) < depth || depth >= maxDepth || deepest + 1 > maxDepth) return false;
        block.forEach(element => setDepth(element, depthOf(element) + 1));
        return true;
    };

    const outdent = item => {
        if (depthOf(item) <= 0) return false;
        blockOf(item).forEach(element => setDepth(element, depthOf(element) - 1));
        return true;
    };

    const removeBlock = item => {
        const block = blockOf(item);
        const next = block[block.length - 1].nextElementSibling;
        const previous = item.previousElementSibling;
        block.forEach(element => element.remove());
        if (next) return next.querySelector('input[name="label"]');
        if (previous) return previous.querySelector('input[name="label"]');
        return document.getElementById(tree().dataset.addBox);
    };

    const onAction = (button, item) => {
        const action = button.dataset.spMenuAction;
        if (action === "remove") {
            const target = removeBlock(item);
            normalize();
            target?.focus();
            return;
        }

        const moved = action === "up" ? moveUp(item)
            : action === "down" ? moveDown(item)
            : action === "indent" ? indent(item)
            : outdent(item);
        normalize();
        refreshLabels(item);
        button.focus();
        return moved;
    };

    const addItem = (label, url) => {
        const item = document.getElementById("sp-menu-item-template").content.firstElementChild.cloneNode(true);
        item.querySelector('input[name="label"]').value = label;
        item.querySelector('input[name="url"]').value = url;
        tree().append(item);
        refreshLabels(item);
        return item;
    };

    const addChecked = box => {
        const checked = [...box.querySelectorAll('input[type=checkbox]:checked')];
        if (checked.length === 0) return;
        let first = null;
        checked.forEach(input => {
            const item = addItem(input.dataset.label, input.value);
            first ??= item;
            input.checked = false;
        });
        normalize();
        announceAdded(checked.length);
        first.querySelector('input[name="label"]').focus();
    };

    const addCustom = button => {
        const url = document.getElementById("sp-menu-custom-url");
        const text = document.getElementById("sp-menu-custom-text");
        const error = editor().querySelector("[data-sp-menu-error]");
        const label = text.value.trim();
        const address = url.value.trim();
        const message = label.length === 0 ? button.dataset.needsText : address.length === 0 ? button.dataset.needsUrl : "";
        error.textContent = message;
        error.hidden = message === "";
        if (message) {
            (label.length === 0 ? text : url).focus();
            return;
        }

        const item = addItem(label, address);
        normalize();
        url.value = "";
        text.value = "";
        announceAdded(1);
        item.querySelector('input[name="label"]').focus();
    };

    document.addEventListener("click", event => {
        const action = event.target.closest("[data-sp-menu-action]");
        if (action && tree()?.contains(action)) {
            onAction(action, action.closest(".sp-menu-item"));
            return;
        }

        const add = event.target.closest("[data-sp-menu-add]");
        if (add) {
            addChecked(add.closest("details"));
            return;
        }

        const custom = event.target.closest("[data-sp-menu-add-custom]");
        if (custom) addCustom(custom);
    });

    document.addEventListener("input", event => {
        const filter = event.target.closest("[data-sp-menu-filter]");
        if (filter) {
            const term = filter.value.trim().toLowerCase();
            filter.closest("details").querySelectorAll(".sp-menu-choice").forEach(choice => {
                choice.hidden = term.length > 0 && !choice.textContent.toLowerCase().includes(term);
            });
            return;
        }

        const label = event.target.closest('.sp-menu-item input[name="label"]');
        if (label) refreshLabels(label.closest(".sp-menu-item"));
    });

    document.addEventListener("dragstart", event => {
        const item = event.target.closest?.(".sp-menu-item");
        if (!item || !tree()?.contains(item)) return;
        dragged = item;
        event.dataTransfer.effectAllowed = "move";
        event.dataTransfer.setData("text/plain", labelOf(item));
    });

    document.addEventListener("dragover", event => {
        const target = event.target.closest?.(".sp-menu-item");
        if (!dragged || !target || !tree()?.contains(target) || blockOf(dragged).includes(target)) return;
        event.preventDefault();
        event.dataTransfer.dropEffect = "move";
    });

    document.addEventListener("drop", event => {
        const target = event.target.closest?.(".sp-menu-item");
        if (!dragged || !target || !tree()?.contains(target)) return;
        event.preventDefault();
        const block = blockOf(dragged);
        if (block.includes(target)) return;

        let previous = target.previousElementSibling;
        if (previous && block.includes(previous)) previous = block[0].previousElementSibling;
        const rect = target.getBoundingClientRect();
        const offset = rtl() ? rect.right - event.clientX : event.clientX - rect.left;
        const current = depthOf(dragged);
        const deepest = Math.max(...block.map(depthOf));
        const cap = previous ? Math.min(depthOf(previous) + 1, maxDepth) : 0;
        const wanted = Math.round(offset / step);
        const depth = Math.max(0, Math.min(wanted, cap, maxDepth - (deepest - current)));

        insertBlock(block, target);
        block.forEach(element => setDepth(element, depthOf(element) + (depth - current)));
        normalize();
        dragged = null;
    });

    document.addEventListener("dragend", () => { dragged = null; });

    const init = () => {
        if (!tree() || tree().dataset.ready) return;
        tree().dataset.ready = "true";
        itemsOf().forEach(refreshLabels);
        normalize();
    };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init);
    else init();
    document.addEventListener("sp:page", init);
})();

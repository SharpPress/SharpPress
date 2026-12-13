(function () {
    var rtl = document.documentElement.dir === "rtl";
    var hoverDevice = window.matchMedia("(hover: hover)");
    var open = null;
    var anchorPoint = null;
    var samples = [];
    var windowMs = 120;
    var minSpeed = 0.05;
    var slack = 24;

    function inside(rect, x, y) {
        return x >= rect.left && x <= rect.right && y >= rect.top && y <= rect.bottom;
    }

    function side(px, py, ax, ay, bx, by) {
        return (px - bx) * (ay - by) - (ax - bx) * (py - by);
    }

    function inTriangle(px, py, ax, ay, bx, by, cx, cy) {
        var d1 = side(px, py, ax, ay, bx, by);
        var d2 = side(px, py, bx, by, cx, cy);
        var d3 = side(px, py, cx, cy, ax, ay);
        var negative = d1 < 0 || d2 < 0 || d3 < 0;
        var positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    function record(x, y, time) {
        samples.push({ x: x, y: y, time: time });
        while (samples.length > 2 && time - samples[0].time > windowMs) {
            samples.shift();
        }
    }

    function velocity() {
        if (samples.length < 2) {
            return null;
        }
        var first = samples[0];
        var last = samples[samples.length - 1];
        var elapsed = last.time - first.time;
        if (elapsed <= 0) {
            return null;
        }
        return { x: (last.x - first.x) / elapsed, y: (last.y - first.y) / elapsed };
    }

    function parentOf(target) {
        return target && target.closest ? target.closest(".menu-parent") : null;
    }

    function panelOf(parent) {
        return parent.querySelector(":scope > .menu-sub");
    }

    function anchorOf(parent) {
        return parent.querySelector(":scope > .menu-item");
    }

    function place(parent) {
        var sub = panelOf(parent);
        var anchor = anchorOf(parent);
        if (!sub || !anchor || getComputedStyle(sub).position !== "fixed") {
            return;
        }
        var rect = anchor.getBoundingClientRect();
        var sidebar = parent.closest(".sidebar");
        var base = sidebar && getComputedStyle(sidebar).transform !== "none"
            ? sidebar.getBoundingClientRect()
            : { left: 0, top: 0, right: document.documentElement.clientWidth };
        if (rtl) {
            sub.style.left = "auto";
            sub.style.right = (base.right - rect.left) + "px";
        } else {
            sub.style.right = "auto";
            sub.style.left = (rect.right - base.left) + "px";
        }
        var top = rect.top;
        var limit = window.innerHeight - 8;
        var height = sub.offsetHeight;
        if (top + height > limit) {
            top = Math.max(8, limit - height);
        }
        sub.style.top = (top - base.top) + "px";
    }

    function setOpen(parent) {
        if (open === parent) {
            return;
        }
        if (open) {
            open.classList.remove("is-open");
        }
        open = parent;
        anchorPoint = null;
        if (parent) {
            parent.classList.add("is-open");
            place(parent);
        }
    }

    function headingTowardPanel(panel, x, y) {
        var near = rtl ? panel.right : panel.left;
        var vel = velocity();
        if (!vel) {
            return false;
        }
        var speed = Math.sqrt(vel.x * vel.x + vel.y * vel.y);
        if (speed < minSpeed) {
            return anchorPoint !== null && inTriangle(x, y, anchorPoint.x, anchorPoint.y, near, panel.top, near, panel.bottom);
        }
        if (Math.abs(vel.x) < 0.01) {
            return false;
        }
        var reach = (near - x) / vel.x;
        if (reach < 0) {
            return false;
        }
        var hit = y + vel.y * reach;
        return hit >= panel.top - slack && hit <= panel.bottom + slack;
    }

    function evaluate(x, y) {
        if (!open) {
            return;
        }
        if (inside(anchorOf(open).getBoundingClientRect(), x, y)) {
            anchorPoint = { x: x, y: y };
            return;
        }
        var panel = panelOf(open).getBoundingClientRect();
        if (inside(panel, x, y)) {
            return;
        }
        if (headingTowardPanel(panel, x, y)) {
            return;
        }
        setOpen(null);
    }

    document.addEventListener("pointerover", function (event) {
        if (!hoverDevice.matches) {
            return;
        }
        record(event.clientX, event.clientY, event.timeStamp);
        var parent = parentOf(event.target);
        if (parent && parent === open) {
            return;
        }
        if (open) {
            evaluate(event.clientX, event.clientY);
            if (open) {
                return;
            }
        }
        if (parent) {
            setOpen(parent);
        }
    }, true);

    document.addEventListener("pointermove", function (event) {
        if (!hoverDevice.matches) {
            return;
        }
        record(event.clientX, event.clientY, event.timeStamp);
        evaluate(event.clientX, event.clientY);
    }, true);

    document.addEventListener("focusin", function (event) {
        var parent = parentOf(event.target);
        if (parent) {
            setOpen(parent);
        }
    }, true);

    document.addEventListener("focusout", function (event) {
        var parent = parentOf(event.target);
        if (!parent || parent !== open) {
            return;
        }
        if (event.relatedTarget && parent.contains(event.relatedTarget)) {
            return;
        }
        if (!parent.matches(":hover")) {
            setOpen(null);
        }
    }, true);

    document.addEventListener("scroll", function (event) {
        if (open && event.target.closest && event.target.closest(".sidebar")) {
            place(open);
        }
    }, true);

    window.addEventListener("resize", function () {
        if (open) {
            place(open);
        }
    });

    document.documentElement.addEventListener("mouseleave", function () {
        setOpen(null);
    });

    document.addEventListener("htmx:beforeSwap", function () {
        setOpen(null);
    });
})();

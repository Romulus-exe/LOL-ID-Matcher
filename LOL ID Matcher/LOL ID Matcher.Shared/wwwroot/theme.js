// Thème clair/sombre (Bootstrap 5.3 : attribut data-bs-theme sur <html>).
// Chargé dans <head> pour appliquer le thème avant l'affichage (pas de flash blanc).
(function () {
    var KEY = "lol-theme";

    function apply(theme) {
        document.documentElement.setAttribute("data-bs-theme", theme);
    }

    var saved = null;
    try { saved = localStorage.getItem(KEY); } catch (e) { }
    if (saved !== "light" && saved !== "dark") {
        saved = "dark"; // Par défaut : thème sombre, comme le client LoL
    }
    apply(saved);

    window.lolTheme = {
        get: function () {
            return document.documentElement.getAttribute("data-bs-theme") || "light";
        },
        toggle: function () {
            var next = window.lolTheme.get() === "dark" ? "light" : "dark";
            apply(next);
            try { localStorage.setItem(KEY, next); } catch (e) { }
            return next;
        }
    };

    // Petits utilitaires d'affichage.
    window.lolUi = {
        // Publie la hauteur de l'en-tête collant dans --lol-header-height (elle change s'il passe sur deux lignes),
        // pour coller d'autres éléments juste en dessous.
        trackHeader: function () {
            var header = document.querySelector(".app-header");
            if (!header) return;
            var update = function () {
                document.documentElement.style.setProperty("--lol-header-height", header.offsetHeight + "px");
            };
            update();
            if (window.ResizeObserver) new ResizeObserver(update).observe(header);
        },

        // Fait défiler jusqu'à l'élément s'il n'est pas entièrement visible (sous l'en-tête collant),
        // puis place le curseur dans son premier champ.
        reveal: function (element) {
            if (!element) return;
            var header = document.querySelector(".app-header");
            var top = header ? header.getBoundingClientRect().bottom : 0;
            var rect = element.getBoundingClientRect();
            if (rect.top < top || rect.bottom > window.innerHeight) {
                element.scrollIntoView({ behavior: "smooth", block: "start" });
            }
            var field = element.querySelector("input, select, textarea");
            if (field) field.focus({ preventScroll: true });
        },

        // Fait défiler jusqu'à la ligne d'un joueur (au milieu de l'écran) et la fait briller un instant.
        // Rien ne se passe si la ligne est masquée par un filtre ou la recherche.
        revealRow: function (playerId) {
            var row = document.querySelector('tr[data-player-id="' + playerId + '"]');
            if (!row) return;
            row.scrollIntoView({ behavior: "smooth", block: "center" });
            row.classList.remove("flash");
            void row.offsetWidth; // relance l'animation si elle était déjà en cours
            row.classList.add("flash");
            setTimeout(function () { row.classList.remove("flash"); }, 2200);
        }
    };
})();

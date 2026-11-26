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
})();

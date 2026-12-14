// Helper JS kecil untuk interop Blazor (tanpa dependency).
window.sxScrollLog = function (element) {
    if (!element) return;
    element.scrollTop = element.scrollHeight;
};

window.sxCopy = function (text) {
    if (!text) return false;
    if (navigator.clipboard && navigator.clipboard.writeText) {
        return navigator.clipboard.writeText(text).catch(function () { return false; });
    }
    return false;
};

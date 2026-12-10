window.clayModelEquipmentForm = {
    refreshOpener() {
        try {
            if (!window.opener || window.opener.closed) return false;
            if (typeof window.opener.refresh === "function") {
                window.opener.refresh();
                return true;
            }
        } catch (_) {
            return false;
        }
        return false;
    },
    close() {
        window.close();
        setTimeout(() => {
            if (!window.closed && window.history.length > 1) window.history.back();
        }, 100);
    }
};

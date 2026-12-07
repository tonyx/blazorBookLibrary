(function () {
    let deferredPrompt = null;

    function isStandaloneMode() {
        return window.matchMedia('(display-mode: standalone)').matches || window.navigator.standalone === true;
    }

    async function triggerInstall() {
        if (!deferredPrompt) {
            return false;
        }

        const promptEvent = deferredPrompt;
        deferredPrompt = null;
        syncInstallButton();

        promptEvent.prompt();
        const choiceResult = await promptEvent.userChoice;
        return choiceResult && choiceResult.outcome === 'accepted';
    }

    function syncInstallButton() {
        const btn = document.getElementById('pwa-install-btn');
        if (!btn) {
            return;
        }

        if (!btn.dataset.pwaBound) {
            btn.dataset.pwaBound = 'true';
            btn.addEventListener('click', () => {
                void triggerInstall();
            });
        }

        const shouldShow = Boolean(deferredPrompt) && !isStandaloneMode();
        btn.classList.toggle('d-none', !shouldShow);
    }

    if ('serviceWorker' in navigator) {
        window.addEventListener('load', () => {
            navigator.serviceWorker
                .register('/service-worker.js', { scope: '/', updateViaCache: 'none' })
                .catch((err) => {
                    console.warn('Service worker registration failed:', err);
                });
        });
    }

    window.addEventListener('beforeinstallprompt', (event) => {
        event.preventDefault();
        deferredPrompt = event;
        syncInstallButton();
    });

    window.addEventListener('appinstalled', () => {
        deferredPrompt = null;
        syncInstallButton();
    });

    document.addEventListener('DOMContentLoaded', syncInstallButton);
    document.addEventListener('enhancedload', syncInstallButton);

    window.biblioNetPwa = {
        canInstall: () => Boolean(deferredPrompt) && !isStandaloneMode(),
        promptInstall: triggerInstall
    };
})();

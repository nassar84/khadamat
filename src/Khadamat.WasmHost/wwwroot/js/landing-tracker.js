/**
 * Khadamawy Landing Page Analytics & Event Tracker (landing-tracker.js)
 * Tracks visitor engagement, user type conversions (Provider vs Client), 
 * app store downloads, QR code scans/downloads, and marketing campaign sources.
 */
(function (window) {
    'use strict';

    const STORAGE_KEY = 'khadamat_landing_analytics';

    function getStorageData() {
        try {
            const raw = localStorage.getItem(STORAGE_KEY);
            return raw ? JSON.parse(raw) : {
                visits: 0,
                providerClicks: 0,
                clientClicks: 0,
                storeDownloads: 0,
                qrDownloads: 0,
                contactClicks: 0,
                events: []
            };
        } catch (e) {
            return { visits: 0, providerClicks: 0, clientClicks: 0, storeDownloads: 0, qrDownloads: 0, contactClicks: 0, events: [] };
        }
    }

    function saveStorageData(data) {
        try {
            // Keep last 100 events to prevent excessive storage
            if (data.events && data.events.length > 100) {
                data.events = data.events.slice(-100);
            }
            localStorage.setItem(STORAGE_KEY, JSON.stringify(data));
        } catch (e) {
            console.warn('[LandingTracker] Could not save storage data', e);
        }
    }

    function logEvent(eventName, payload) {
        const timestamp = new Date().toISOString();
        const data = getStorageData();
        
        const eventItem = {
            event: eventName,
            timestamp: timestamp,
            payload: payload || {}
        };
        data.events.push(eventItem);

        // Counter increments
        if (eventName === 'page_view') data.visits++;
        else if (eventName === 'select_provider') data.providerClicks++;
        else if (eventName === 'select_client') data.clientClicks++;
        else if (eventName === 'store_download') data.storeDownloads++;
        else if (eventName === 'qr_download') data.qrDownloads++;
        else if (eventName === 'contact_click') data.contactClicks++;

        saveStorageData(data);

        // Forward to external analytics if installed
        if (typeof window.gtag === 'function') {
            window.gtag('event', eventName, payload);
        }
        if (typeof window.fbq === 'function') {
            window.fbq('trackCustom', eventName, payload);
        }

        console.log(`%c[LandingTracker] ${eventName}`, 'color: #6366f1; font-weight: bold;', payload);
    }

    window.landingTracker = {
        init: function () {
            const urlParams = new URLSearchParams(window.location.search);
            const source = urlParams.get('utm_source') || urlParams.get('source') || (document.referrer ? 'referral' : 'direct');
            const campaign = urlParams.get('utm_campaign') || urlParams.get('campaign') || 'general_qr';
            const medium = urlParams.get('utm_medium') || 'qr_code';
            const ref = urlParams.get('ref') || null;

            logEvent('page_view', {
                path: window.location.pathname,
                source: source,
                campaign: campaign,
                medium: medium,
                ref: ref,
                screenWidth: window.innerWidth,
                isMobile: window.innerWidth <= 768
            });

            return {
                source: source,
                campaign: campaign,
                isMobile: window.innerWidth <= 768
            };
        },

        trackUserType: function (type) {
            logEvent(type === 'provider' ? 'select_provider' : 'select_client', {
                userType: type,
                screenTime: performance.now()
            });
        },

        trackStoreDownload: function (userType) {
            logEvent('store_download', {
                userType: userType || 'general',
                store: 'google_play',
                url: 'https://play.google.com/store/apps/details?id=com.nassar84.khadamawy'
            });
        },

        trackQrDownload: function (qrType) {
            logEvent('qr_download', {
                qrType: qrType || 'store_qr'
            });
        },

        trackContact: function (channel) {
            logEvent('contact_click', {
                channel: channel || 'whatsapp'
            });
        },

        getSummary: function () {
            return getStorageData();
        }
    };

})(window);

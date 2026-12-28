// These package builds ship unchanged in the frontend artifact used by the Node-free host.
export const vendorScripts = {
    "chart.umd.js": "chart.js/dist/chart.umd.js",
    "cropper.min.js": "cropperjs/dist/cropper.min.js",
    "heic-to.js": "heic-to/dist/csp/heic-to.js",
    "jszip.min.js": "jszip/dist/jszip.min.js",
    // Uploads and the proof editor also run on browsers without Map.getOrInsertComputed.
    "pdf.min.js": "pdfjs-dist/legacy/build/pdf.min.mjs",
    "pdf.worker.min.js": "pdfjs-dist/legacy/build/pdf.worker.min.mjs",
    "validator.min.js": "validator/validator.min.js"
};

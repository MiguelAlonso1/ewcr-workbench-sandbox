export async function transfer(name, mediaType, source, preview) {
    const tab = preview ? window.open("about:blank", "_blank") : null;
    if (preview && !tab) throw new Error("Allow pop-ups to open the attachment.");
    if (tab) tab.opener = null;

    let url;
    try {
        url = URL.createObjectURL(new Blob([await source.arrayBuffer()], { type: mediaType }));
        if (tab) {
            tab.location.replace(url);
        } else {
            const link = document.createElement("a");
            link.href = url;
            link.download = name;
            link.click();
        }
    } catch (error) {
        tab?.close();
        throw error;
    } finally {
        if (url) setTimeout(() => URL.revokeObjectURL(url), 60_000);
    }
}

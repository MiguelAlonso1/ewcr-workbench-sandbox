window.workbench = {
  async validPhoto() {
    const inputs = Array.from(document.querySelectorAll('.photo-upload input[type=file]'));
    const file = inputs.findLast(input => input.files.length > 0)?.files[0];
    if (!file) return false;
    const img = await createImageBitmap(file);
    const ok = img.width * img.height <= 32000000;
    img.close();
    return ok;
  },
  narrow() {return window.matchMedia('(max-width: 959px)').matches;},
  start(ref) {
    document.onkeydown = e => {
      if (e.key === 'F11' || e.key === 'Escape') {
        e.preventDefault();
        ref.invokeMethodAsync('Toggle',e.key==='Escape');
      }
    };
    document.onfullscreenchange = () => ref.invokeMethodAsync('Sync', !!document.fullscreenElement);
    const mode = localStorage.getItem('theme') || 'System';
    this.theme(mode);
    return mode;
  },
  theme(mode) {
    localStorage.setItem('theme',mode);
    document.documentElement.dataset.theme = mode;
  },
  async screen(on) {
    if(on) await document.documentElement.requestFullscreen().catch(()=>{});
    else if(document.fullscreenElement) await document.exitFullscreen();
  }
};

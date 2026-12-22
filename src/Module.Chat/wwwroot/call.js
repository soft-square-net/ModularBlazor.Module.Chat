// Chat calls (T5a): one WebRTC call at a time between two people. The page (Chat.razor) does the signalling through the
// chat API; this file only owns the browser objects (microphone, camera, RTCPeerConnection, the <video> elements).
// Media never touches the server: it flows browser to browser, or through the TURN server when there is no direct path.
window.chatCall = (() => {
  let pc = null, stream = null, host = null, pending = [], remoteSet = false;

  const q = (id) => document.getElementById(id);

  function attach(id, s, muted) {
    const el = q(id);
    if (!el) return;
    el.muted = !!muted;
    el.srcObject = s;
    el.play?.().catch(() => { /* autoplay refused: the user's click on Accept already allows it */ });
  }

  /** Asks for the microphone (and camera), makes the connection. Returns "" or an error key the page translates. */
  async function open(dotnet, iceServers, video, relayOnly) {
    close();
    host = dotnet;
    if (!navigator.mediaDevices?.getUserMedia || !window.RTCPeerConnection) return "unsupported";
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true, video: !!video });
    } catch (e) {
      return e && e.name === "NotFoundError" ? "nodevice" : "denied";
    }
    // With another organisation the media only goes through the relay: neither side sees the other's network address.
    pc = new RTCPeerConnection({ iceServers: iceServers || [], iceTransportPolicy: relayOnly ? "relay" : "all" });
    remoteSet = false;
    stream.getTracks().forEach((t) => pc.addTrack(t, stream));
    pc.onicecandidate = (e) => { if (e.candidate) host.invokeMethodAsync("OnCallIce", JSON.stringify(e.candidate)); };
    pc.ontrack = (e) => attach("ch-call-remote", e.streams[0], false);
    pc.onconnectionstatechange = () => host.invokeMethodAsync("OnCallState", pc ? pc.connectionState : "closed");
    attach("ch-call-local", stream, true);
    return "";
  }

  async function flush() {
    remoteSet = true;
    for (const c of pending.splice(0)) { try { await pc.addIceCandidate(JSON.parse(c)); } catch { /* a stale candidate */ } }
  }

  async function offer() {
    const o = await pc.createOffer();
    await pc.setLocalDescription(o);
    return JSON.stringify(pc.localDescription);
  }

  async function answer(offerJson) {
    await pc.setRemoteDescription(JSON.parse(offerJson));
    await flush();
    const a = await pc.createAnswer();
    await pc.setLocalDescription(a);
    return JSON.stringify(pc.localDescription);
  }

  async function setAnswer(answerJson) {
    await pc.setRemoteDescription(JSON.parse(answerJson));
    await flush();
  }

  async function candidate(json) {
    if (!pc || !remoteSet) { pending.push(json); return; }
    try { await pc.addIceCandidate(JSON.parse(json)); } catch { /* ignore */ }
  }

  /** Mutes (kind "audio") or hides (kind "video") the local track; returns whether it is now enabled. */
  function toggle(kind) {
    const tracks = stream ? stream.getTracks().filter((t) => t.kind === kind) : [];
    if (tracks.length === 0) return false;
    const on = !tracks[0].enabled;
    tracks.forEach((t) => { t.enabled = on; });
    return on;
  }

  function close() {
    try { pc?.close(); } catch { /* already closed */ }
    stream?.getTracks().forEach((t) => t.stop());
    pc = null; stream = null; pending = []; remoteSet = false;
    const r = q("ch-call-remote"), l = q("ch-call-local");
    if (r) r.srcObject = null;
    if (l) l.srcObject = null;
  }

  return { open, offer, answer, setAnswer, candidate, toggle, close };
})();

/** Saves text as a file in the browser (the user's own data export): no server round trip. */
window.chatDownload = (name, text) => {
  const url = URL.createObjectURL(new Blob([text], { type: "application/json" }));
  const a = document.createElement("a");
  a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

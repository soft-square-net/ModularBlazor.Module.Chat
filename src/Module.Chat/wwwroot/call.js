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

/**
 * Group calls (T7): the browser connects to the media server with the token the module issued, publishes the microphone (and
 * camera) once, and receives everyone else from the server. This file only owns the browser objects; who may join is decided
 * by the module. The client library (LiveKit, Apache-2.0, see lib/LICENSE-livekit-client.txt) is loaded on the first group call.
 */
window.chatRoom = (() => {
  let room = null, host = null, lib = null;
  const base = new URL("./", import.meta.url);

  const grid = () => document.getElementById("ch-room-grid");

  function load() {
    if (lib || window.LivekitClient) { lib = window.LivekitClient; return Promise.resolve(); }
    return new Promise((resolve, reject) => {
      const s = document.createElement("script");
      s.src = new URL("lib/livekit-client.umd.js", base).href;
      s.onload = () => { lib = window.LivekitClient; resolve(); };
      s.onerror = () => reject(new Error("lib"));
      document.head.appendChild(s);
    });
  }

  // In a room shared by two organisations the token carries the person's organisation in the metadata; show it next to the name.
  function label(p) {
    let org = "";
    try { org = (JSON.parse(p.metadata || "{}").org || "").toString(); } catch (_) { /* no metadata */ }
    const name = p.name || p.identity;
    return org ? name + " \u00b7 " + org : name;
  }

  function tile(id, name, local) {
    let el = document.getElementById("ch-tile-" + id);
    if (el) return el;
    el = document.createElement("figure");
    el.id = "ch-tile-" + id;
    el.className = "ch-tile" + (local ? " ch-tile-local" : "");
    const cap = document.createElement("figcaption");
    cap.textContent = name || id;
    cap.dir = "auto";
    el.appendChild(cap);
    grid()?.appendChild(el);
    return el;
  }

  function untile(id) { document.getElementById("ch-tile-" + id)?.remove(); }

  function count() { host?.invokeMethodAsync("OnRoomCount", room ? room.remoteParticipants.size + 1 : 0); }

  function attach(track, participant) {
    const el = tile(participant.identity, label(participant), participant === room.localParticipant);
    if (participant !== room.localParticipant || track.kind === "video") {
      const media = track.attach();
      media.dataset.kind = track.kind;
      el.insertBefore(media, el.firstChild);
    }
  }

  /** Connects and publishes. Returns "" or an error key the page translates. */
  async function join(dotnet, url, token, video) {
    leave();
    host = dotnet;
    try { await load(); } catch { return "unsupported"; }
    if (!navigator.mediaDevices?.getUserMedia) return "unsupported";
    const { Room, RoomEvent, Track } = lib;
    room = new Room({ adaptiveStream: true, dynacast: true });
    room
      .on(RoomEvent.TrackSubscribed, (track, _pub, participant) => attach(track, participant))
      .on(RoomEvent.TrackUnsubscribed, (track) => track.detach().forEach((e) => e.remove()))
      .on(RoomEvent.ParticipantConnected, (p) => { tile(p.identity, label(p), false); count(); })
      .on(RoomEvent.ParticipantDisconnected, (p) => { untile(p.identity); count(); })
      .on(RoomEvent.ActiveSpeakersChanged, (speakers) => {
        const ids = new Set(speakers.map((p) => p.identity));
        grid()?.querySelectorAll(".ch-tile").forEach((t) => t.classList.toggle("ch-speaking", ids.has(t.id.slice(8))));
      })
      .on(RoomEvent.Disconnected, () => { const had = room; room = null; if (had) host?.invokeMethodAsync("OnRoomEnded"); });
    try {
      await room.connect(url, token);
    } catch {
      room = null;
      return "connect";
    }
    try {
      await room.localParticipant.setMicrophoneEnabled(true);
      if (video) await room.localParticipant.setCameraEnabled(true);
    } catch (e) {
      const name = e && e.name;
      leave();
      return name === "NotFoundError" ? "nodevice" : "denied";
    }
    const me = room.localParticipant;
    tile(me.identity, label(me), true);
    me.trackPublications.forEach((pub) => { if (pub.track && pub.kind === Track.Kind.Video) attach(pub.track, me); });
    room.remoteParticipants.forEach((p) => {
      tile(p.identity, label(p), false);
      p.trackPublications.forEach((pub) => { if (pub.track) attach(pub.track, p); });
    });
    count();
    return "";
  }

  /** Mutes or unmutes the microphone, or turns the camera off or on. Returns whether it is now on. */
  async function toggle(kind) {
    if (!room) return false;
    const p = room.localParticipant;
    if (kind === "audio") { await p.setMicrophoneEnabled(!p.isMicrophoneEnabled); return p.isMicrophoneEnabled; }
    await p.setCameraEnabled(!p.isCameraEnabled);
    return p.isCameraEnabled;
  }

  function leave() {
    const had = room;
    room = null;
    try { had?.disconnect(); } catch { /* already gone */ }
    if (grid()) grid().replaceChildren();
  }

  return { join, toggle, leave };
})();

/** Saves text as a file in the browser (the user's own data export): no server round trip. */
window.chatDownload = (name, text) => {
  const url = URL.createObjectURL(new Blob([text], { type: "application/json" }));
  const a = document.createElement("a");
  a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

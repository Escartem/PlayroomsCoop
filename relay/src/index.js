// Passes messages between a host and up to three players. Nothing is stored.
// Address: /<KEY>/host/<CODE> or /<KEY>/join/<CODE>, with ?v=<mod version>
import { DurableObject } from "cloudflare:workers";

const MAX_PLAYERS = 3;
const MAX_MESSAGE = 32 * 1024;

// Shown to the player. RelayTransport.cs knows the numbers.
const HOST_LEFT = [4001, "The host left"];
const WRONG_VERSION = [4003, "The host has a different version of the mod"];
const NO_ROOM = [4004, "No room with that code"];
const FULL = [4008, "The room is full"];
const TAKEN = [4009, "That code is in use"];

export default {
  async fetch(request, env) {
    const [key, role, code] = new URL(request.url).pathname.split("/").slice(1);
    if (!env.KEY || key !== env.KEY) return new Response("Not found", { status: 404 });
    if (request.headers.get("Upgrade") !== "websocket") return new Response("The relay is running");
    if (!/^(host|join)$/.test(role) || !/^[A-Z]{6}$/.test(code)) return new Response("Bad address", { status: 400 });
    return env.ROOMS.getByName(code).fetch(request);
  },
};

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong")); // doesn't wake the room
  }

  async fetch(request) {
    const url = new URL(request.url);
    const version = url.searchParams.get("v");
    const [client, server] = Object.values(new WebSocketPair());
    const problem = url.pathname.split("/")[2] === "host"
      ? this.addHost(server, version, request.headers.get("X-Room-Secret"))
      : this.addPlayer(server, version);
    if (problem) {
      server.accept();
      server.close(...problem);
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  addHost(socket, version, secret) {
    const old = this.host();
    if (old && old.deserializeAttachment().secret !== secret) return TAKEN;
    this.ctx.acceptWebSocket(socket, ["host"]);
    socket.serializeAttachment({ id: 0, version, secret });
    old?.close(4000, "Reconnected"); // same host, lost its connection
    socket.send("you 0");
    for (const player of this.players()) socket.send(`joined ${player.deserializeAttachment().id}`);
  }

  addPlayer(socket, version) {
    const host = this.host();
    if (!host) return NO_ROOM;
    if (host.deserializeAttachment().version !== version) return WRONG_VERSION;
    const taken = this.players().map((p) => p.deserializeAttachment().id);
    let id = 1;
    while (taken.includes(id)) id++;
    if (id > MAX_PLAYERS) return FULL;
    this.ctx.acceptWebSocket(socket, ["player"]);
    socket.serializeAttachment({ id });
    socket.send(`you ${id}`);
    host.send(`joined ${id}`);
  }

  webSocketMessage(socket, message) {
    if (typeof message === "string" || message.byteLength > MAX_MESSAGE) return socket.close(1009, "Bad message");
    const { id } = socket.deserializeAttachment();
    if (id === 0) {
      // Everyone gets everything and picks out what's for them
      for (const player of this.players()) player.send(message);
    } else {
      const tagged = new Uint8Array(message.byteLength + 1);
      tagged[0] = id;
      tagged.set(new Uint8Array(message), 1);
      this.host()?.send(tagged);
    }
  }

  webSocketClose(socket) {
    const { id, gone } = socket.deserializeAttachment();
    if (gone) return; // a close can follow an error
    socket.serializeAttachment({ id, gone: true });
    try { socket.close(); } catch { /* already closed */ }
    if (id !== 0) this.host()?.send(`left ${id}`);
    else if (!this.host(socket)) for (const player of this.players()) player.close(...HOST_LEFT);
  }

  webSocketError(socket) {
    this.webSocketClose(socket);
  }

  host(except) {
    return this.open("host").find((s) => s !== except);
  }

  players() {
    return this.open("player");
  }

  open(tag) {
    return this.ctx.getWebSockets(tag).filter((s) => s.readyState === WebSocket.OPEN);
  }
}

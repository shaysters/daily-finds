import { DurableObject } from "cloudflare:workers";

// Keeps one locked copy for each sync code. It cannot open them, and never gets the code itself.
// The place comes from the code and says which copy is meant. The pass comes from the code too, and only a fingerprint of it is kept.

const MOST = 7_000_000, DAY = 86_400_000, UNUSED = 365 * DAY;
const say = (status, headers = {}) => new Response(null, { status, headers: { "Cache-Control": "no-store", ...headers } });

/** With the newer kind of address, one home has the whole first half to itself. */
function home(address) {
  if (!address.includes(":")) return address;
  const [front, back] = address.split("::");
  const start = front.split(":").filter(Boolean), end = (back ?? "").split(":").filter(Boolean);
  const all = back === undefined ? start : [...start, ...Array(Math.max(0, 8 - start.length - end.length)).fill("0"), ...end];
  return all.slice(0, 4).join(":");
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const place = /^\/v1\/([0-9a-f]{64})(\/replaced)?$/.exec(url.pathname);
    if (!place || url.search) return say(404);
    const way = place[2] ? (request.method === "POST" ? "replace" : null) : { GET: "read", PUT: "write", DELETE: "remove" }[request.method];
    if (!way) return say(405);
    const pass = /^Bearer ([0-9a-f]{64})$/.exec(request.headers.get("Authorization") ?? "");
    if (!pass) return say(401);
    // Only counted for a minute by Cloudflare, and never kept here.
    const who = home(request.headers.get("CF-Connecting-IP") ?? "here");
    if (!(await env.OFTEN.limit({ key: who })).success) return say(429);
    const starts = way === "write" && request.headers.get("If-None-Match") === "*";
    if (starts && !(await env.NEW.limit({ key: who })).success) return say(429);
    let body = null;
    if (way === "write") {
      if (Number(request.headers.get("Content-Length") ?? 0) > MOST) return say(413);
      body = await request.arrayBuffer();
      if (body.byteLength > MOST) return say(413);
      if (body.byteLength < 29) return say(400);
    }
    const print = [...new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(pass[1])))].map(b => b.toString(16).padStart(2, "0")).join("");
    const copy = env.COPIES.get(env.COPIES.idFromName(place[1]));
    let got = await copy.take(way, print, body, request.headers.get("If-Match"), starts, request.headers.get("If-None-Match"));
    if (way === "replace" && got.status === 404) {
      // The copy was deleted already. The mark is kept all the same, or a device that still has the old code would make the copy again.
      // That saves something new, so it counts like a new code.
      if (!(await env.NEW.limit({ key: who })).success) return say(429);
      got = await copy.take("mark", print);
    }
    const headers = got.version ? { ETag: `"${got.version}"` } : {};
    if (!got.copy) return say(got.status, headers);
    return new Response(got.copy, { status: 200, headers: { "Cache-Control": "no-store", "Content-Type": "application/octet-stream", ...headers } });
  }
};

/** One copy. Cloudflare lets only one request at a time in, so two devices cannot write over each other. */
export class Copy extends DurableObject {
  async take(way, print, body, over, starts, known) {
    const about = await this.ctx.storage.get("about");
    // Only a new code or a mark saves something for a place that does not exist, so guessing fills nothing up.
    if (!about) {
      if (way === "mark") {
        await this.ctx.storage.put("about", { print, replaced: true });
        return { status: 204 };
      }
      if (way !== "write") return { status: 404 };
      if (!starts) return { status: 412 };
      return this.keep({ print, version: 0 }, body);
    }
    if (about.print !== print) return { status: 401 };
    if (about.replaced) return { status: 410 };
    // The copy can have been made again just before the mark.
    if (way === "replace" || way === "mark") {
      // Only this much stays, and for good, so an old code never starts to work again.
      await this.ctx.storage.deleteAlarm();
      await this.ctx.storage.delete("copy");
      await this.ctx.storage.put("about", { print, replaced: true });
      return { status: 204 };
    }
    if (way === "remove") {
      await this.ctx.storage.deleteAlarm();
      await this.ctx.storage.deleteAll();
      return { status: 204 };
    }
    if (way === "read") {
      if (Date.now() - about.used > DAY) await this.ctx.storage.put("about", { ...about, used: Date.now() });
      if (known === `"${about.version}"`) return { status: 304, version: about.version };
      return { status: 200, version: about.version, copy: await this.ctx.storage.get("copy") };
    }
    if (starts || over !== `"${about.version}"`) return { status: 412 };
    return this.keep(about, body);
  }

  async keep(about, body) {
    // By chance as well, so a copy that was removed and made again never looks like the old one.
    const version = `${Date.now()}-${crypto.randomUUID()}`;
    await this.ctx.storage.put({ copy: body, about: { print: about.print, version, used: Date.now() } });
    if ((await this.ctx.storage.getAlarm()) === null) await this.ctx.storage.setAlarm(Date.now() + UNUSED);
    return { status: 200, version };
  }

  async alarm() {
    const about = await this.ctx.storage.get("about");
    if (about?.replaced) return;
    if (about && Date.now() - about.used < UNUSED) await this.ctx.storage.setAlarm(about.used + UNUSED);
    else await this.ctx.storage.deleteAll();
  }
}

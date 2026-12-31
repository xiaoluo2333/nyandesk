const ts = new TextEncoder(), es = new TextDecoder();
function ot(e) {
  return ts.encode(e);
}
function ns(e) {
  return es.decode(e);
}
function ct(...e) {
  let t = 0;
  for (const s of e)
    t += s.length;
  const n = new Uint8Array(t);
  let i = 0;
  for (const s of e)
    n.set(s, i), i += s.length;
  return n;
}
function Xt(e, t) {
  if (e.length !== t.length)
    return !1;
  let n = 0;
  for (let i = 0; i < e.length; i++)
    n |= (e[i] ?? 0) ^ (t[i] ?? 0);
  return n === 0;
}
function ss(e) {
  return fn(e).replace(/=+$/u, "").replace(/\+/gu, "-").replace(/\//gu, "_");
}
function is(e) {
  const t = e.replace(/-/gu, "+").replace(/_/gu, "/"), n = t + "=".repeat((4 - t.length % 4) % 4);
  return dn(n);
}
function fn(e) {
  if (typeof btoa != "function")
    throw new Error("当前环境不支持 Base64 编码。");
  let t = "";
  for (const n of e)
    t += String.fromCharCode(n);
  return btoa(t);
}
function dn(e) {
  if (typeof atob != "function")
    throw new Error("当前环境不支持 Base64 解码。");
  const t = atob(e), n = new Uint8Array(t.length);
  for (let i = 0; i < t.length; i++)
    n[i] = t.charCodeAt(i);
  return n;
}
function de(e) {
  const t = new Uint8Array(e);
  if (typeof crypto < "u" && typeof crypto.getRandomValues == "function")
    return crypto.getRandomValues(t), t;
  throw new Error("当前环境不支持安全随机数。");
}
function ge(e, t, n) {
  e[t] = n >>> 8 & 255, e[t + 1] = n & 255;
}
function pn(e, t, n) {
  e[t] = n >>> 16 & 255, e[t + 1] = n >>> 8 & 255, e[t + 2] = n & 255;
}
function mt(e, t, n) {
  e[t] = n >>> 24 & 255, e[t + 1] = n >>> 16 & 255, e[t + 2] = n >>> 8 & 255, e[t + 3] = n & 255;
}
function at(e, t, n) {
  let i = n;
  for (let s = 7; s >= 0; s--)
    e[t + s] = Number(i & 0xffn), i >>= 8n;
}
function me(e, t) {
  return (e[t] ?? 0) << 8 | (e[t + 1] ?? 0);
}
function rs(e, t) {
  return (e[t] ?? 0) << 16 | (e[t + 1] ?? 0) << 8 | (e[t + 2] ?? 0);
}
function Tt(e, t) {
  let n = 0n;
  for (let i = 0; i < 8; i++)
    n = n << 8n | BigInt(e[t + i] ?? 0);
  return n;
}
function wn(e) {
  return e instanceof Uint8Array ? e : ArrayBuffer.isView(e) ? new Uint8Array(e.buffer, e.byteOffset, e.byteLength) : new Uint8Array(e);
}
function os(e) {
  for (const t of e)
    if (t !== 0)
      return !1;
  return !0;
}
const cs = (e) => e / 2 ** 32 | 0, as = (e) => e >>> 0;
function ls(e, t, n, i) {
  const s = cs(n), r = as(n);
  e.setUint32(t, i ? r : s, i), e.setUint32(t + 4, i ? s : r, i);
}
function pe(e) {
  return e instanceof Uint8Array || ArrayBuffer.isView(e) && e.constructor.name === "Uint8Array" && "BYTES_PER_ELEMENT" in e && e.BYTES_PER_ELEMENT === 1;
}
const Pt = (e) => e ? `"${e}" ` : "";
function X(e, t = "") {
  if (typeof e != "number")
    throw new TypeError(Pt(t) + "expected number, got " + typeof e);
  if (!Number.isSafeInteger(e) || e < 0)
    throw new RangeError(Pt(t) + "expected integer >= 0, got " + e);
  return e;
}
function be(e, t = "outputLen") {
  if (X(e, t), e >= 2 ** 29)
    throw new RangeError(Pt(t) + "expected fewer than 2^29 bytes");
  return e;
}
function hs(e, t = "") {
  if (typeof e != "boolean")
    throw new TypeError(Pt(t) + "expected boolean, got type=" + typeof e);
  return e;
}
function Q(e, t, n = "") {
  if (pe(e) && (t === void 0 || e.length === t))
    return e;
  t !== void 0 && X(t, "length");
  const i = pe(e), s = t !== void 0 ? ` of length ${t}` : "", r = i ? `length=${e.length}` : `type=${typeof e}`, o = Pt(n) + "expected Uint8Array" + s + ", got " + r;
  throw i ? new RangeError(o) : new TypeError(o);
}
function Ee(e) {
  if (typeof e != "function" || typeof e.create != "function")
    throw new TypeError("expected hash wrapped by utils.createHasher");
  if (Object.prototype.hasOwnProperty.call(e, "tupleMode") && e.tupleMode)
    throw new TypeError("expected a byte-stream hash");
  if (X(e.outputLen), X(e.blockLen), e.outputLen < 1 || e.blockLen < 1)
    throw new Error("hash blockLen / outputLen must be >= 1");
}
function _t(e, t = !0) {
  if (t !== !0 && t !== !1)
    throw new TypeError('"checkFinished" expected boolean, got type=' + typeof t);
  if (e.destroyed)
    throw new Error("hash was destroyed");
  if (t && e.finished)
    throw new Error("digest() was already called");
}
function yn(e, t) {
  Q(e, void 0, "output");
  const n = t.outputLen;
  if (!(e.length >= n))
    throw new RangeError('"output" expected length >= ' + n);
}
function it(...e) {
  for (let t = 0; t < e.length; t++)
    e[t].fill(0);
}
function Fe(e) {
  return new DataView(e.buffer, e.byteOffset, e.byteLength);
}
const gn = /* @ts-ignore */ typeof Uint8Array.from([]).toHex == "function" && typeof Uint8Array.fromHex == "function", us = /* @__PURE__ */ Array.from({ length: 256 }, (e, t) => t.toString(16).padStart(2, "0"));
function ve(e) {
  if (Q(e), gn)
    return e.toHex();
  const t = [];
  let n = "";
  for (const i of e)
    t.push(us[i]), t.length === 4096 && (n += t.join(""), t.length = 0);
  return n + t.join("");
}
function He(e) {
  return e >= 48 && e <= 57 ? e - 48 : e >= 65 && e <= 70 ? e - 55 : e >= 97 && e <= 102 ? e - 87 : void 0;
}
function mn(e) {
  if (typeof e != "string")
    throw new TypeError("hex string expected, got " + typeof e);
  if (gn)
    try {
      return Uint8Array.fromHex(e);
    } catch (s) {
      throw s instanceof SyntaxError ? new RangeError(s.message) : s;
    }
  const t = e.length, n = t / 2;
  if (t % 2)
    throw new RangeError("hex string expected, got unpadded hex of length " + t);
  const i = new Uint8Array(n);
  for (let s = 0, r = 0; s < n; s++, r += 2) {
    const o = He(e.charCodeAt(r)), c = He(e.charCodeAt(r + 1));
    if (o === void 0 || c === void 0) {
      const a = e[r] + e[r + 1];
      throw new RangeError('hex string expected, got non-hex character "' + a + '" at index ' + r);
    }
    i[s] = o * 16 + c;
  }
  return i;
}
function fs(...e) {
  let t = 0;
  for (let i = 0; i < e.length; i++) {
    const s = e[i];
    Q(s), t += s.length;
  }
  const n = new Uint8Array(t);
  for (let i = 0, s = 0; i < e.length; i++) {
    const r = e[i];
    n.set(r, s), s += r.length;
  }
  return n;
}
function ds(e, t) {
  try {
    return be(e.outputLen), e.update(t).digest();
  } catch (n) {
    throw e.destroy(), n;
  }
}
function ps(e) {
  let t;
  try {
    return t = new Uint8Array(be(e.outputLen)), e.digestInto(t), t;
  } catch (n) {
    throw t && it(t), e.destroy(), n;
  }
}
function bn(e, t, n, i = !1) {
  const s = Uint8Array.prototype, r = Object.getPrototypeOf, o = ArrayBuffer.isView, c = Object.prototype.hasOwnProperty, a = Object.getOwnPropertyDescriptor(r(s), Symbol.toStringTag).get;
  return Object.freeze(Object.assign((h, u) => (
    // These intrinsic checks cannot invoke input-controlled code: Proxies fail isView before
    // getPrototypeOf, while subclasses, Buffer, cross-realm views, and forged metadata stay on the
    // stateful path. Passing all checks guarantees a plain Uint8Array, so abytes(msg) is skipped.
    i && u !== void 0 || !o(h) || r(h) !== s || a.call(h) !== "Uint8Array" || c.call(h, "length") || c.call(h, "buffer") || c.call(h, "byteOffset") || c.call(h, "byteLength") || h.length > t ? e(h, u) : n(h, h.length)
  ), e));
}
function ws(e, t, n) {
  const i = t(void 0);
  return e.outputLen = i.outputLen, e.blockLen = i.blockLen, e.canXOF = i.canXOF, e.create = (s) => t(s), n && Object.assign(e, n), Object.freeze(e);
}
function En(e, t) {
  return ws((i, s) => {
    const r = e(s);
    try {
      return r.update(i).digest();
    } catch (o) {
      throw r.destroy(), o;
    }
  }, e, t);
}
function ys(e = 32) {
  X(e, "bytesLength");
  const t = typeof globalThis == "object" ? globalThis.crypto : null;
  if (typeof t?.getRandomValues != "function")
    throw new Error("crypto.getRandomValues must be defined");
  if (e > 65536)
    throw new RangeError(`"bytesLength" expected <= 65536, got ${e}`);
  return t.getRandomValues(new Uint8Array(e));
}
const vn = (e) => ({
  // Current NIST hashAlgs suffixes used here fit in one DER subidentifier octet.
  // Larger suffix values would need base-128 OID encoding and a different length byte.
  oid: Uint8Array.from([6, 9, 96, 134, 72, 1, 101, 3, 4, 2, e])
});
class Tn {
  blockLen;
  outputLen;
  canXOF = !1;
  padOffset;
  isLE;
  // For partial updates less than block size
  buffer;
  view;
  finished = !1;
  length = 0;
  pos = 0;
  destroyed = !1;
  constructor(t, n, i, s) {
    X(t, "blockLen"), X(n, "outputLen"), X(i, "padOffset"), hs(s, "isLE"), this.blockLen = t, this.outputLen = n, this.padOffset = i, this.isLE = s, this.buffer = new Uint8Array(t), this.view = Fe(this.buffer);
  }
  update(t) {
    _t(this), Q(t);
    const { view: n, buffer: i, blockLen: s } = this, r = t.length;
    let o = !1;
    for (let c = 0; c < r; ) {
      const a = Math.min(s - this.pos, r - c);
      if (a === s) {
        if (r - c < 2 * s && t.byteLength - c >= s) {
          i.set(r === s ? t : t.subarray(c, c + s)), this.process(n, 0), i.fill(0), c += s, o = !0;
          continue;
        }
        const l = Fe(t);
        for (; s <= r - c; c += s)
          this.process(l, c);
        o = !0;
        continue;
      }
      i.set(c === 0 && a === r ? t : t.subarray(c, c + a), this.pos), this.pos += a, c += a, this.pos === s && (this.process(n, 0), this.pos = 0, o = !0);
    }
    return this.length += t.length, o && this.roundClean(), this;
  }
  digestInto(t) {
    _t(this), yn(t, this), this.finished = !0;
    const { buffer: n, view: i, blockLen: s, isLE: r } = this;
    let { pos: o } = this;
    n[o++] = 128, n.fill(0, o), this.padOffset > s - o && (this.process(i, 0), n.fill(0)), ls(i, s - 8, this.length * 8, r), this.process(i, 0), this.roundClean();
    const c = this.outputLen, a = c / 4, l = this.get();
    if (c % 4 || a > l.length)
      throw new Error("invalid outputLen");
    for (let h = 0, u = 0; h < a; h++, u += 4) {
      const d = l[h];
      r ? (t[u] = d, t[u + 1] = d >>> 8, t[u + 2] = d >>> 16, t[u + 3] = d >>> 24) : (t[u] = d >>> 24, t[u + 1] = d >>> 16, t[u + 2] = d >>> 8, t[u + 3] = d);
    }
  }
  digest() {
    const { buffer: t, outputLen: n } = this;
    this.digestInto(t);
    const i = t.slice(0, n);
    return this.destroy(), i;
  }
  _cloneIntoMeta(t) {
    const { buffer: n, length: i, finished: s, destroyed: r, pos: o } = this;
    return t.destroyed = r, t.finished = s, t.length = i, t.pos = o, o && t.buffer.set(n), t;
  }
  clone() {
    return this._cloneInto();
  }
}
function Bn(e, t, n) {
  let i = 0;
  for (let s = 2, r = 0; r < e.length; s++) {
    let o = 2;
    for (; s % o; )
      o++;
    if (o === s) {
      const c = t(s) % 1 * 4294967296 | 0;
      e[r++] = c, i = (i << 5) - i + c | 0;
    }
  }
  if (i !== n)
    throw new Error("invalid SHA2 constants");
  return e;
}
const Sn = /* @__PURE__ */ Bn(
  /* @__PURE__ */ new Uint32Array(8),
  Math.sqrt,
  -1516613119
), In = /* @__PURE__ */ Uint32Array.from([
  1779033703,
  4089235720,
  3144134277,
  2227873595,
  1013904242,
  4271175723,
  2773480762,
  1595750129,
  1359893119,
  2917565137,
  2600822924,
  725511199,
  528734635,
  4215389547,
  1541459225,
  327033209
]), Ke = /* @__PURE__ */ Bn(
  /* @__PURE__ */ new Int32Array(64),
  Math.cbrt,
  -366505483
), Vt = /* @__PURE__ */ new Int32Array(/* @__PURE__ */ new ArrayBuffer(64));
let re = !1;
function Rn(e, t, n) {
  e[t] = n >>> 24, e[t + 1] = n >>> 16, e[t + 2] = n >>> 8, e[t + 3] = n;
}
const gs = /* @__PURE__ */ new Int32Array(8);
function xn(e, t) {
  let n = e[0], i = e[1], s = e[2], r = e[3], o = e[4], c = e[5], a = e[6], l = e[7], h = 0, u = 0;
  for (let d = 0; d < 64; d += 2) {
    const y = d & 15;
    let B = t[y];
    if (d >= 16) {
      const x = t[y + 1 & 15], S = t[y + 14 & 15];
      B = (B + ((x >>> 7 | x << 25) ^ (x >>> 18 | x << 14) ^ x >>> 3) | 0) + (t[y + 9 & 15] + ((S >>> 17 | S << 15) ^ (S >>> 19 | S << 13) ^ S >>> 10) | 0) | 0, t[y] = B;
    }
    h = ((l + Ke[d] | 0) + B | 0) + (a ^ o & (c ^ a)) | 0, h = h + ((o >>> 6 | o << 26) ^ (o >>> 11 | o << 21) ^ (o >>> 25 | o << 7)) | 0, u = ((n >>> 2 | n << 30) ^ (n >>> 13 | n << 19) ^ (n >>> 22 | n << 10)) + (n & i ^ s & (n ^ i)) | 0, l = a, a = c, c = o, o = r + h | 0, r = s, s = i, i = n, n = h + u | 0;
    const R = d + 1 & 15;
    let b = t[R];
    if (d >= 16) {
      const x = t[R + 1 & 15], S = t[R + 14 & 15];
      b = (b + ((x >>> 7 | x << 25) ^ (x >>> 18 | x << 14) ^ x >>> 3) | 0) + (t[R + 9 & 15] + ((S >>> 17 | S << 15) ^ (S >>> 19 | S << 13) ^ S >>> 10) | 0) | 0, t[R] = b;
    }
    h = ((l + Ke[d + 1] | 0) + b | 0) + (a ^ o & (c ^ a)) | 0, h = h + ((o >>> 6 | o << 26) ^ (o >>> 11 | o << 21) ^ (o >>> 25 | o << 7)) | 0, u = ((n >>> 2 | n << 30) ^ (n >>> 13 | n << 19) ^ (n >>> 22 | n << 10)) + (n & i ^ s & (n ^ i)) | 0, l = a, a = c, c = o, o = r + h | 0, r = s, s = i, i = n, n = h + u | 0;
  }
  e[0] = n + e[0] | 0, e[1] = i + e[1] | 0, e[2] = s + e[2] | 0, e[3] = r + e[3] | 0, e[4] = o + e[4] | 0, e[5] = c + e[5] | 0, e[6] = a + e[6] | 0, e[7] = l + e[7] | 0;
}
function ms(e, t, n, i, s, r) {
  r.set(n);
  for (let c = 0; ; c += 64) {
    const a = Math.min(64, Math.max(0, t - c));
    let l = 0;
    for (; l + 4 <= a; l += 4) {
      const y = c + l;
      s[l >>> 2] = e[y] << 24 | e[y + 1] << 16 | e[y + 2] << 8 | e[y + 3];
    }
    for (let y = l >>> 2; y < 16; y++)
      s[y] = 0;
    let h = 0, u = 24;
    for (; l < a; l++, u -= 8)
      h |= e[c + l] << u;
    t >= c && a < 64 && (s[l >>> 2] = h | 128 << u);
    const d = t - c < 56;
    if (d && (s[15] = t * 8), xn(r, s), d)
      break;
  }
  const o = new Uint8Array(i);
  for (let c = 0; c < i; c += 4)
    Rn(o, c, r[c >>> 2]);
  return o;
}
function bs(e, t, n, i) {
  const s = !re, r = s ? Vt : new Int32Array(16), o = s ? gs : new Int32Array(8);
  s && (re = !0);
  try {
    return ms(e, t, n, i, r, o);
  } finally {
    for (let c = 0; c < 16; c++)
      r[c] = 0;
    for (let c = 0; c < 8; c++)
      o[c] = 0;
    s && (re = !1);
  }
}
function Es(e, t) {
  const n = e.outputLen;
  return bn(e, 119, (i, s) => bs(i, s, t, n));
}
class vs extends Tn {
  // Chaining value in one Int32Array(8), updated in place by the shared sha256Compress().
  S;
  constructor(t, n) {
    super(64, t, 8, !1);
    const i = new Int32Array(8);
    i.set(n), this.S = i;
  }
  get() {
    return this.S;
  }
  _cloneInto(t) {
    return (t ||= new this.constructor()).S.set(this.S), this._cloneIntoMeta(t);
  }
  process(t, n) {
    for (let i = 0; i < 16; i++, n += 4)
      Vt[i] = t.getInt32(n, !1);
    xn(this.S, Vt);
  }
  roundClean() {
    for (let t = 0; t < 16; t++)
      Vt[t] = 0;
  }
  destroy() {
    this.destroyed = !0, this.buffer.fill(0);
    for (let t = 0; t < 8; t++)
      this.S[t] = 0;
  }
}
class Ts extends vs {
  constructor() {
    super(32, Sn);
  }
}
const Ne = /* @__PURE__ */ (() => {
  const e = new Uint32Array(160), t = BigInt, n = t(2), i = t(3), s = t(2 ** 32);
  for (let r = 2, o = 0; o < 160; r++) {
    let c = 2;
    for (; r % c; )
      c++;
    if (c < r)
      continue;
    const a = t(r) << t(192);
    let l = t(Math.ceil(Math.cbrt(r) * 2 ** 40)) << t(24), h;
    do
      h = l, l = (n * h + a / (h * h)) / i;
    while (l < h);
    e[o++] = Number(h / s), e[o++] = Number(h % s);
  }
  return e;
})(), Gt = /* @__PURE__ */ new Uint32Array(16), Yt = /* @__PURE__ */ new Uint32Array(16), Bs = /* @__PURE__ */ new Int32Array(16);
let oe = !1;
function An(e, t, n) {
  let i = e[0] | 0, s = e[1] | 0, r = e[2] | 0, o = e[3] | 0, c = e[4] | 0, a = e[5] | 0, l = e[6] | 0, h = e[7] | 0, u = e[8] | 0, d = e[9] | 0, y = e[10] | 0, B = e[11] | 0, R = e[12] | 0, b = e[13] | 0, x = e[14] | 0, S = e[15] | 0;
  for (let w = 0; w < 80; w++) {
    const m = w & 15;
    if (w >= 16) {
      const f = t[m + 1 & 15], g = n[m + 1 & 15], T = t[m + 14 & 15], I = n[m + 14 & 15], _ = f >>> 1 ^ g << 31 ^ f >>> 8 ^ g << 24 ^ f >>> 7, F = f << 31 ^ g >>> 1 ^ f << 24 ^ g >>> 8 ^ f << 25 ^ g >>> 7, N = T >>> 19 ^ I << 13 ^ T << 3 ^ I >>> 29 ^ T >>> 6, q = T << 13 ^ I >>> 19 ^ T >>> 29 ^ I << 3 ^ T << 26 ^ I >>> 6, Z = n[m + 9 & 15] + n[m] + (F >>> 0) + (q >>> 0);
      t[m] = t[m + 9 & 15] + t[m] + _ + N + (Z / 2 ** 32 | 0), n[m] = Z;
    }
    const v = u >>> 14 ^ d << 18 ^ u >>> 18 ^ d << 14 ^ u << 23 ^ d >>> 9, D = u << 18 ^ d >>> 14 ^ u << 14 ^ d >>> 18 ^ u >>> 9 ^ d << 23, C = (S >>> 0) + Ne[2 * w + 1] + n[m] + ((b ^ d & (B ^ b)) >>> 0) + (D >>> 0), U = x + Ne[2 * w] + t[m] + (R ^ u & (y ^ R)) + v, O = i >>> 28 ^ s << 4 ^ i << 30 ^ s >>> 2 ^ i << 25 ^ s >>> 7, A = i << 4 ^ s >>> 28 ^ i >>> 2 ^ s << 30 ^ i >>> 7 ^ s << 25, H = i & r ^ c & (i ^ r), M = s & o ^ a & (s ^ o);
    x = R, S = b, R = y, b = B, y = u, B = d;
    const K = (h >>> 0) + C;
    u = l + U + (K / 2 ** 32 | 0) | 0, d = K | 0, l = c, h = a, c = r, a = o, r = i, o = s;
    const $ = C + (A >>> 0) + (M >>> 0);
    i = U + O + H + ($ / 2 ** 32 | 0) | 0, s = $ | 0;
  }
  let E = (e[1] >>> 0) + (s >>> 0);
  e[0] += i + (E / 2 ** 32 | 0), e[1] = E, E = (e[3] >>> 0) + (o >>> 0), e[2] += r + (E / 2 ** 32 | 0), e[3] = E, E = (e[5] >>> 0) + (a >>> 0), e[4] += c + (E / 2 ** 32 | 0), e[5] = E, E = (e[7] >>> 0) + (h >>> 0), e[6] += l + (E / 2 ** 32 | 0), e[7] = E, E = (e[9] >>> 0) + (d >>> 0), e[8] += u + (E / 2 ** 32 | 0), e[9] = E, E = (e[11] >>> 0) + (B >>> 0), e[10] += y + (E / 2 ** 32 | 0), e[11] = E, E = (e[13] >>> 0) + (b >>> 0), e[12] += R + (E / 2 ** 32 | 0), e[13] = E, E = (e[15] >>> 0) + (S >>> 0), e[14] += x + (E / 2 ** 32 | 0), e[15] = E;
}
function $e(e, t, n) {
  if (n + 4 <= t)
    return e[n] << 24 | e[n + 1] << 16 | e[n + 2] << 8 | e[n + 3];
  let i = 0;
  for (let s = 0; s < 4 && n + s <= t; s++)
    i |= (n + s < t ? e[n + s] : 128) << 24 - 8 * s;
  return i;
}
function Ss(e, t, n, i, s, r, o) {
  s.set(n);
  const c = t < 112 ? 128 : 256;
  for (let l = 0; l < c; l += 128) {
    for (let h = 0; h < 16; h++)
      r[h] = $e(e, t, l + h * 8), o[h] = $e(e, t, l + h * 8 + 4);
    l + 128 === c && (o[15] = t * 8), An(s, r, o);
  }
  const a = new Uint8Array(i);
  for (let l = 0; l < i; l += 4)
    Rn(a, l, s[l >>> 2]);
  return a;
}
function Is(e, t, n, i) {
  const s = !oe, r = s ? Bs : new Int32Array(16), o = s ? Gt : new Uint32Array(16), c = s ? Yt : new Uint32Array(16);
  s && (oe = !0);
  try {
    return Ss(e, t, n, i, r, o, c);
  } finally {
    it(r, o, c), s && (oe = !1);
  }
}
function Rs(e, t) {
  const n = e.outputLen;
  return bn(e, 239, (i, s) => Is(i, s, t, n));
}
class xs extends Tn {
  // Chaining value as sixteen high/low u32 halves: Ah, Al, Bh, Bl, ..., Hh, Hl. The shared
  // compressor updates it in place, so `process()` copies no state in or out. Int32Array matches
  // the compressor's other callers (one element type at every call site).
  S;
  constructor(t, n) {
    super(128, t, 16, !1), this.S = new Int32Array(n);
  }
  get() {
    return this.S;
  }
  _cloneInto(t) {
    return (t ||= new this.constructor()).S.set(this.S), this._cloneIntoMeta(t);
  }
  process(t, n) {
    for (let i = 0; i < 16; i++, n += 8)
      Gt[i] = t.getUint32(n), Yt[i] = t.getUint32(n + 4);
    An(this.S, Gt, Yt);
  }
  roundClean() {
    it(Gt, Yt);
  }
  destroy() {
    this.destroyed = !0, it(this.buffer, this.S);
  }
}
class As extends xs {
  constructor() {
    super(64, In);
  }
}
const Y = /* @__PURE__ */ Es(
  /* @__PURE__ */ En(() => new Ts(), /* @__PURE__ */ vn(1)),
  Sn
), On = /* @__PURE__ */ Rs(
  /* @__PURE__ */ En(() => new As(), /* @__PURE__ */ vn(3)),
  In
), Rt = ot("NyanDesk/device-code/v1"), Cn = 1000000000n, qe = (1n << 64n) - 1n, Os = qe - qe % Cn;
function _n(e, t = 0) {
  if (e.length !== 32)
    throw new Error("设备公钥必须为 32 字节。");
  const n = new Uint8Array(Rt.length + 1 + 32 + 4 + 1);
  n.set(Rt, 0), n[Rt.length] = 0, n.set(e, Rt.length + 1), mt(n, Rt.length + 1 + 32, t);
  for (let i = 0; i < 256; i++) {
    n[n.length - 1] = i;
    const s = Y(n), r = Tt(s, 0);
    if (r < Os)
      return (r % Cn).toString().padStart(9, "0");
  }
  throw new Error("设备码派生失败。");
}
function Cs(e) {
  const t = e.trim(), n = t.replace(/\D/gu, "");
  return n.length !== 9 || t.length !== 9 && !(t.length === 11 && t[3] === "-" && t[7] === "-") ? null : n;
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
function kn(e, t, n = () => {
}) {
  if (!Array.isArray(e))
    throw new TypeError(`"${t}" expected array, got type=${typeof e}`);
  for (let i = 0; i < e.length; i++)
    n(e[i], `${t}[${i}]`);
  return e;
}
const W = (e, t, n) => Q(e, t, n), ee = X;
function vt(e, t = "object") {
  if (e === null || typeof e != "object" || Array.isArray(e) || ArrayBuffer.isView(e) || Object.prototype.toString.call(e) !== "[object Object]")
    throw new TypeError(t === "object" ? "expected valid options object" : `"${t}" expected object, got type=${typeof e}`);
  return e;
}
const je = (e, t) => Object.prototype.hasOwnProperty.call(e, t);
function k(e, t) {
  const n = e;
  if (je(n, t))
    return e[t];
  if (t in n) {
    for (let i = Object.getPrototypeOf(n); i !== null; i = Object.getPrototypeOf(i))
      if (je(i, t)) {
        if (i === Object.prototype)
          return;
        throw new TypeError(`param "${String(t)}" is invalid: expected own property`);
      }
  }
}
function kt(e, t) {
  if (typeof e != "function")
    throw new TypeError(`"${t}" is invalid: expected function, got ${typeof e}`);
  return e;
}
const _s = ve, ze = (...e) => fs(...e), ks = (e) => mn(e), Te = pe, Be = (e) => ys(e), Jt = /* @__PURE__ */ BigInt(0), We = /* @__PURE__ */ BigInt(1), Ls = (e) => e ? `"${e}" ` : "";
function rt(e, t = "") {
  if (typeof e != "boolean")
    throw new TypeError(Ls(t) + "expected boolean, got type=" + typeof e);
  return e;
}
function Ps(e) {
  if (typeof e == "bigint") {
    if (!gt(e))
      throw new RangeError("positive bigint expected, got " + e);
  } else
    ee(e);
  return e;
}
function we(e, t = "") {
  if (typeof e != "number") {
    const n = t && `"${t}" `;
    throw new TypeError(n + "expected number, got type=" + typeof e);
  }
  if (!Number.isSafeInteger(e)) {
    const n = t && `"${t}" `;
    throw new RangeError(n + "expected safe integer, got " + e);
  }
}
function Ln(e) {
  if (typeof e != "string")
    throw new TypeError("hex string expected, got " + typeof e);
  return e === "" ? Jt : BigInt("0x" + e);
}
function Pn(e) {
  return Ln(ve(e));
}
function Bt(e) {
  return Ln(ve(st(Q(e)).reverse()));
}
function Dn(e, t) {
  if (X(t), t === 0)
    throw new Error("zero output length is invalid");
  e = Ps(e);
  const n = t * 2, i = e.toString(16);
  if (i.length > n)
    throw new RangeError("number is too large");
  return mn(i.padStart(n, "0"));
}
function Mn(e, t) {
  return Dn(e, t).reverse();
}
function st(e) {
  return Uint8Array.from(W(e));
}
function gt(e) {
  return typeof e == "bigint" && Jt <= e;
}
function Un(e, t, n) {
  return gt(e) && gt(t) && gt(n) && t <= e && e < n;
}
function Lt(e, t, n, i) {
  if (!Un(t, n, i))
    throw new RangeError("expected valid " + e + ": " + n + " <= n < " + i + ", got " + t);
}
function Ds(e) {
  if (e < Jt)
    throw new Error("expected non-negative bigint, got " + e);
  return e === Jt ? 0 : e.toString(2).length;
}
const Ms = (e) => (ee(e, "n"), (We << BigInt(e)) - We);
function lt(e, t = {}, n = {}, i = "object") {
  vt(e, i), vt(t, "fields"), vt(n, "optFields");
  function s(o, c, a) {
    const l = i === "object" ? `param "${String(o)}"` : `"${i}.${String(o)}"`;
    let h;
    if (!a && c === "function")
      h = e[o];
    else
      try {
        h = k(e, o);
      } catch {
        throw new TypeError(`${l} is invalid: expected own property`);
      }
    if (a && h === void 0)
      return;
    const u = typeof h;
    if (u !== c || h === null)
      throw new TypeError(`${l} is invalid: expected ${c}, got ${u}`);
  }
  const r = (o, c) => Object.entries(o).forEach(([a, l]) => s(a, l, c));
  r(t, !1), r(n, !0);
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
const z = /* @__PURE__ */ BigInt(0), P = /* @__PURE__ */ BigInt(1), wt = /* @__PURE__ */ BigInt(2), Fn = /* @__PURE__ */ BigInt(3), Se = /* @__PURE__ */ BigInt(4), Hn = /* @__PURE__ */ BigInt(5), Us = /* @__PURE__ */ BigInt(7), Kn = /* @__PURE__ */ BigInt(8), Fs = /* @__PURE__ */ BigInt(9), Hs = /* @__PURE__ */ BigInt(15), Nn = /* @__PURE__ */ BigInt(16), Ks = /* @__PURE__ */ BigInt("0x10000000000000000");
function L(e, t) {
  if (t <= z)
    throw new Error("mod: expected positive modulus, got " + t);
  const n = e % t;
  return n >= z ? n : t + n;
}
function Ns(e, t, n) {
  if (n <= P)
    throw new Error("pow: expected modulus > 1, got " + n);
  if (typeof t != "bigint")
    throw new TypeError("invalid exponent: expected bigint, got " + typeof t);
  if (t < z)
    throw new Error("invalid exponent, negatives unsupported");
  if (t === z)
    return P;
  if (t === P)
    return e;
  let i = e % n;
  if (i < z && (i += n), t < Ks) {
    let c = P;
    for (; t > z; )
      t & P && (c = c * i % n), i = i * i % n, t >>= P;
    return c;
  }
  const s = [];
  for (; t > z; )
    s.push(Number(t & Hs)), t >>= Se;
  const r = new Array(16);
  r[0] = P, r[1] = i;
  for (let c = 2; c < 16; c++)
    r[c] = r[c - 1] * i % n;
  let o = r[s[s.length - 1]];
  for (let c = s.length - 2; c >= 0; c--) {
    o = o * o % n, o = o * o % n, o = o * o % n, o = o * o % n;
    const a = s[c];
    a !== 0 && (o = o * r[a] % n);
  }
  return o;
}
function G(e, t, n) {
  if (n <= P)
    throw new Error("pow2: expected modulus > 1, got " + n);
  if (t < z)
    throw new Error("pow2: expected non-negative exponent, got " + t);
  let i = e;
  for (; t-- > z; )
    i *= i, i %= n;
  return i;
}
function Ze(e, t) {
  if (e === z)
    throw new Error("invert: expected non-zero number");
  if (t <= P)
    throw new Error("invert: expected modulus > 1, got " + t);
  let n = L(e, t), i = t, s = z, r = P;
  for (; n !== z; ) {
    const c = i / n, a = i - n * c, l = s - r * c;
    i = n, n = a, s = r, r = l;
  }
  if (i !== P)
    throw new Error("invert: does not exist");
  return L(s, t);
}
function Ie(e, t, n) {
  const i = e;
  if (!i.eql(i.sqr(t), n))
    throw new Error("Cannot find square root");
}
function Re(e, t) {
  if ((e & P) === z)
    throw new Error(t + ": expected odd modulus, got " + e);
}
function $n(e, t) {
  const n = e, i = (n.ORDER + P) / Se, s = n.pow(t, i);
  return Ie(n, s, t), s;
}
function $s(e, t) {
  const n = e, i = (n.ORDER - Hn) / Kn, s = n.mul(t, wt), r = n.pow(s, i), o = n.mul(t, r), c = n.mul(n.mul(o, wt), r), a = n.mul(o, n.sub(c, n.ONE));
  return Ie(n, a, t), a;
}
function qs(e) {
  const t = xe(e), n = qn(e), i = n(t, t.neg(t.ONE)), s = n(t, i), r = n(t, t.neg(i)), o = (e + Us) / Nn;
  return ((c, a) => {
    const l = c;
    let h = l.pow(a, o), u = l.mul(h, i);
    const d = l.mul(h, s), y = l.mul(h, r), B = l.eql(l.sqr(u), a), R = l.eql(l.sqr(d), a);
    h = l.cmov(h, u, B), u = l.cmov(y, d, R);
    const b = l.eql(l.sqr(u), a), x = l.cmov(h, u, b);
    return Ie(l, x, a), x;
  });
}
function qn(e) {
  if (e < Fn)
    throw new Error("sqrt is not defined for small field");
  Re(e, "tonelliShanks");
  let t = e - P, n = 0;
  for (; t % wt === z; )
    t /= wt, n++;
  let i = wt;
  const s = xe(e);
  for (; Qt(s, i) === 1; )
    if (i++ > 1e3)
      throw new Error("Cannot find square root: probably non-prime P");
  if (n === 1)
    return $n;
  let r = s.pow(i, t);
  const o = (t + P) / wt;
  return function(a, l) {
    const h = a;
    if (h.is0(l))
      return l;
    if (Qt(h, l) !== 1)
      throw new Error("Cannot find square root");
    let u = n, d = h.mul(h.ONE, r), y = h.pow(l, t), B = h.pow(l, o);
    for (; !h.eql(y, h.ONE); ) {
      if (h.is0(y))
        throw new Error("Cannot find square root: probably non-prime P");
      let R = 1, b = h.sqr(y);
      for (; !h.eql(b, h.ONE); )
        if (R++, b = h.sqr(b), R === u)
          throw new Error("Cannot find square root");
      const x = P << BigInt(u - R - 1), S = h.pow(d, x);
      u = R, d = h.sqr(S), y = h.mul(y, d), B = h.mul(B, S);
    }
    return B;
  };
}
function js(e) {
  return Re(e, "Fp.sqrt"), e % Se === Fn ? $n : e % Kn === Hn ? $s : e % Nn === Fs ? qs(e) : qn(e);
}
const zs = (e, t) => (L(e, t) & P) === P, Ws = [
  "create",
  "isValid",
  "is0",
  "neg",
  "inv",
  "sqrt",
  "sqr",
  "eql",
  "add",
  "sub",
  "mul",
  "pow",
  "div",
  "addN",
  "subN",
  "mulN",
  "sqrN"
];
function Dt(e) {
  if (vt(e, "field"), typeof e.ORDER != "bigint")
    throw new TypeError('param "ORDER" is invalid: expected bigint, got ' + typeof e.ORDER);
  we(e.BYTES, "BYTES"), we(e.BITS, "BITS");
  for (const t of Ws)
    kt(e[t], "field." + t);
  if (e.BYTES < 1 || e.BITS < 1)
    throw new Error("invalid field: expected BYTES/BITS > 0");
  if (e.ORDER <= P)
    throw new Error("invalid field: expected ORDER > 1, got " + e.ORDER);
  return e;
}
function jn(e, t, n = !1) {
  Dt(e), kn(t, "nums"), rt(n, "passZero");
  const i = e, s = new Array(t.length).fill(n ? i.ZERO : void 0), r = t.reduce((c, a, l) => i.is0(a) ? c : (s[l] = c, i.mul(c, a)), i.ONE), o = i.inv(r);
  return t.reduceRight((c, a, l) => i.is0(a) ? c : (s[l] = i.mul(c, s[l]), i.mul(c, a)), o), s;
}
function Qt(e, t) {
  Dt(e);
  const n = e;
  Re(n.ORDER, "FpLegendre");
  const i = (n.ORDER - P) / wt, s = n.pow(t, i), r = n.eql(s, n.ONE), o = n.eql(s, n.ZERO), c = n.eql(s, n.neg(n.ONE));
  if (!r && !o && !c)
    throw new Error("invalid Legendre symbol result");
  return r ? 1 : o ? 0 : -1;
}
function Zs(e, t) {
  if (t !== void 0 && ee(t), e <= z)
    throw new Error("invalid n length: expected positive n, got " + e);
  if (t !== void 0 && t < 1)
    throw new Error("invalid n length: expected positive bit length, got " + t);
  const n = Ds(e);
  if (t !== void 0 && t < n)
    throw new Error(`invalid n length: expected nBitLength (${t}) >= bitLen(n) (${n})`);
  const i = t !== void 0 ? t : n, s = Math.ceil(i / 8);
  return { nBitLength: i, nByteLength: s };
}
const Ve = /* @__PURE__ */ new WeakMap();
class Ge {
  ORDER;
  BITS;
  BYTES;
  isLE;
  ZERO = z;
  ONE = P;
  _lengths;
  _mod;
  constructor(t, n = {}) {
    if (t <= P)
      throw new Error("invalid field: expected ORDER > 1, got " + t);
    let i;
    this.isLE = !1, lt(n, {}, {
      BITS: "number",
      sqrt: "function",
      isLE: "boolean",
      allowedLengths: "object",
      modFromBytes: "boolean"
    });
    const s = k(n, "BITS"), r = k(n, "sqrt"), o = k(n, "isLE"), c = k(n, "allowedLengths"), a = k(n, "modFromBytes");
    typeof s == "number" && (i = s), typeof r == "function" && Object.defineProperty(this, "sqrt", { value: r, enumerable: !0 }), typeof o == "boolean" && (this.isLE = o), c && (this._lengths = Object.freeze(c.slice())), typeof a == "boolean" && (this._mod = a);
    const { nBitLength: l, nByteLength: h } = Zs(t, i);
    if (h > 2048)
      throw new Error("invalid field: expected ORDER of <= 2048 bytes");
    this.ORDER = t, this.BITS = l, this.BYTES = h, Object.freeze(this);
  }
  create(t) {
    return L(t, this.ORDER);
  }
  isValid(t) {
    if (typeof t != "bigint")
      throw new TypeError("invalid field element: expected bigint, got " + typeof t);
    return z <= t && t < this.ORDER;
  }
  is0(t) {
    return t === z;
  }
  // is valid and invertible
  isValidNot0(t) {
    return !this.is0(t) && this.isValid(t);
  }
  isOdd(t) {
    return (t & P) === P;
  }
  neg(t) {
    return L(-t, this.ORDER);
  }
  eql(t, n) {
    return t === n;
  }
  sqr(t) {
    return L(t * t, this.ORDER);
  }
  add(t, n) {
    return L(t + n, this.ORDER);
  }
  sub(t, n) {
    return L(t - n, this.ORDER);
  }
  mul(t, n) {
    return L(t * n, this.ORDER);
  }
  pow(t, n) {
    return Ns(t, n, this.ORDER);
  }
  div(t, n) {
    return L(t * Ze(n, this.ORDER), this.ORDER);
  }
  // Same as above, but doesn't normalize
  sqrN(t) {
    return t * t;
  }
  addN(t, n) {
    return t + n;
  }
  subN(t, n) {
    return t - n;
  }
  mulN(t, n) {
    return t * n;
  }
  inv(t) {
    return Ze(t, this.ORDER);
  }
  sqrt(t) {
    let n = Ve.get(this);
    return n || Ve.set(this, n = js(this.ORDER)), n(this, t);
  }
  toBytes(t) {
    return this.isLE ? Mn(t, this.BYTES) : Dn(t, this.BYTES);
  }
  fromBytes(t, n = !1) {
    W(t), rt(n, "skipValidation");
    const { _lengths: i, BYTES: s, isLE: r, ORDER: o, _mod: c } = this;
    if (i) {
      if (t.length < 1 || !i.includes(t.length) || t.length > s)
        throw new Error("Field.fromBytes: expected " + i + " bytes, got " + t.length);
      const l = new Uint8Array(s);
      l.set(t, r ? 0 : l.length - t.length), t = l;
    }
    if (t.length !== s)
      throw new Error("Field.fromBytes: expected " + s + " bytes, got " + t.length);
    let a = r ? Bt(t) : Pn(t);
    if (c && (a = L(a, o)), !n && !this.isValid(a))
      throw new Error("invalid field element: outside of range 0..ORDER");
    return a;
  }
  // TODO: we don't need it here, move out to separate fn
  invertBatch(t) {
    return jn(this, t, !0);
  }
  // We can't move this out because Fp6, Fp12 implement it
  // and it's unclear what to return in there.
  cmov(t, n, i) {
    return rt(i, "condition"), i ? n : t;
  }
}
function xe(e, t = {}) {
  return Object.freeze(Ge.prototype), new Ge(e, t);
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
const Ae = /* @__PURE__ */ BigInt(0), Mt = /* @__PURE__ */ BigInt(1), Vs = /* @__PURE__ */ BigInt(4), ce = 16, Ye = 128, Gs = 5, Xe = 2 ** 31;
function ne(e) {
  const t = e;
  if (typeof t != "function")
    throw new TypeError('"Point" expected constructor, got type=' + typeof e);
  kt(t.fromAffine, "Point.fromAffine"), kt(t.fromBytes, "Point.fromBytes"), kt(t.fromHex, "Point.fromHex"), vt(t.BASE, "Point.BASE"), vt(t.ZERO, "Point.ZERO"), Dt(t.Fp), Dt(t.Fn);
}
function Ys(e, t) {
  ne(e), zn(t, e);
  const n = jn(e.Fp, t.map((i) => i.Z));
  return t.map((i, s) => e.fromAffine(i.toAffine(n[s])));
}
function Xs(e, t, n = 1) {
  if (ee(e, "windowSize"), e < n || e > t)
    throw new RangeError("invalid window size, expected [" + n + ".." + t + "], got W=" + e);
}
function Js(e, t) {
  const n = e * (4 * t + 128);
  if (n > Xe)
    throw new RangeError("invalid window size: table would need ~" + Math.ceil(n / 2 ** 20) + " MiB, max " + Xe / 2 ** 20 + " MiB");
}
function Qs(e, t) {
  if (e !== void 0) {
    kt(e, "randomBytes");
    try {
      const n = e(t);
      if (!Te(n) || n.length !== t)
        return;
    } catch {
      return;
    }
    return e;
  }
}
function zn(e, t) {
  kn(e, "points"), e.forEach((n, i) => {
    if (!(n instanceof t))
      throw new Error("invalid point at index " + i);
  });
}
function ti(e, t, n) {
  if (!Array.isArray(e))
    throw new Error("array of scalars expected");
  e.forEach((i, s) => {
    if (!(n === void 0 ? t.isValid(i) : gt(i) && i < n))
      throw new Error("invalid scalar at index " + s);
  });
}
const Wn = /* @__PURE__ */ new WeakMap();
function ae(e) {
  return Wn.get(e) || 1;
}
function ei(e, t) {
  const n = e.double(), i = [e];
  for (let s = 1; s < t; s++)
    i.push(i[s - 1].add(n));
  return i;
}
function ni(e, t) {
  const n = 2 ** t, i = n / 2, s = BigInt(n - 1), r = [];
  for (; e > Ae; ) {
    let o = 0;
    e & Mt && (o = Number(e & s), o >= i && (o -= n), e -= BigInt(o)), r.push(o), e >>= Mt;
  }
  return r;
}
function si(e, t, n) {
  const i = 2 ** t, s = i / 2, r = BigInt(i - 1), o = BigInt(t), c = [];
  for (let a = 0; a < n; a++) {
    let l = Number(e & r);
    e >>= o, l > s && (l -= i, e += Mt), c.push(l);
  }
  if (e !== Ae)
    throw new Error("invalid wnaf");
  return c;
}
function ii(e, t, n) {
  let i = 0;
  for (const r of n)
    i = Math.max(i, r.length);
  let s = e;
  for (let r = i - 1; r >= 0; r--) {
    r !== i - 1 && (s = s.double());
    for (let o = 0; o < n.length; o++) {
      const c = n[o][r];
      if (c) {
        const a = t[o][Math.abs(c) - 1 >> 1];
        s = s.add(c < 0 ? a.negate() : a);
      }
    }
  }
  return s;
}
class ri {
  Point;
  BASE;
  ZERO;
  randomBytes;
  wnafPrecomputes = /* @__PURE__ */ new WeakMap();
  baseCanBeBlinded;
  bits;
  // Parametrized with a given Point class (not individual point)
  constructor(t, n) {
    ne(t), this.randomBytes = Qs(n, ce), this.Point = t, this.BASE = t.BASE, this.ZERO = t.ZERO, this.bits = t.Fn.BITS;
  }
  /**
   * Creates a signed fixed-window wNAF precomputation table: for every window w, the
   * multiples `[1..2^(W−1)]⋅2^(w⋅W)⋅P`, flattened. All doublings are baked into the table,
   * so cached multiplication is additions-only. `windows = ceil(bits/W) + 1`: the extra
   * window absorbs the final carry of signed-digit recoding.
   * For a 256-bit curve and W=6, the table is 44⋅32 = 1408 points.
   * @param point - Point instance
   * @param W - window size
   * @param bits - scalar bitlength the table must cover
   */
  buildWnafTable(t, n, i) {
    const s = Math.ceil(i / n) + 1, r = 2 ** (n - 1), o = [];
    let c = t;
    for (let a = 0; a < s; a++) {
      let l = c;
      for (let h = 0; h < r; h++)
        o.push(l), l = l.add(c);
      c = o[o.length - 1].double();
    }
    return { W: n, bits: i, windows: s, comp: o };
  }
  /**
   * Implements ec multiplication using precomputed signed fixed-window wNAF tables.
   * Constant-time: fixed window count with one table addition per window — zero digits feed
   * the fake accumulator — and no doublings; the lookup scans the whole window slice.
   * Scalar bounds are validated by the public entry points ({@link ScalarMultiplier.mulCT},
   * {@link ScalarMultiplier.mulCTBlinded}, {@link ScalarMultiplier.mulUnsafe});
   * signedWindowDigits throws if `n` exceeds the table.
   * @returns real and fake (for const-time) points
   */
  wnafCachedCT(t, n) {
    const { W: i, windows: s, comp: r } = t, o = 2 ** (i - 1), c = si(n, i, s);
    let a = this.ZERO, l = this.BASE;
    for (let h = 0; h < s; h++) {
      const u = c[h], d = h * o, y = Math.abs(u) - 1;
      let B = r[d];
      for (let b = 1; b < o; b++)
        B = b === y ? r[d + b] : B;
      const R = B.negate();
      u === 0 ? l = l.add(r[d]) : a = a.add(u < 0 ? R : B);
    }
    return { p: a, f: l };
  }
  // Cache key is point identity plus (W, bits); at most two entries exist per point (public-width
  // `Fn.BITS` and blinded `Fn.BITS + BLIND_BITS`). Callers must not reuse the same point with
  // incompatible `transform(...)` layouts and expect a separate cache entry.
  getWnafPrecomputes(t, n, i, s) {
    let r = this.wnafPrecomputes.get(n), o = r?.find((c) => c.W === t && c.bits === i);
    return o || (o = this.buildWnafTable(n, t, i), typeof s == "function" && (o = { ...o, comp: s(o.comp) }), r || (r = [], this.wnafPrecomputes.set(n, r)), r.push(o)), o;
  }
  assertPoint(t) {
    if (!(t instanceof this.Point))
      throw new TypeError('"point" expected Point instance, got type=' + typeof t);
  }
  // Shared prologue of the constant-time entry points. Rejects scalar 0: in key/signature-style
  // callers a zero scalar means broken upstream plumbing, and concrete Points already reject it.
  // Uses inRange instead of Fn.isValidNot0: validateField() only certifies the arithmetic subset.
  validateMulInput(t, n) {
    if (this.assertPoint(t), !Un(n, Mt, this.Point.Fn.ORDER))
      throw new Error("invalid scalar");
  }
  // Constant-time dispatch shared by mulCT / mulCTBlinded. Un-precomputed points (W===1, e.g.
  // ECDH peer keys) skip building a throwaway cached table in favor of a small fixed-window
  // multiply. `n` must be < 2^bits.
  runCT(t, n, i, s) {
    const r = ae(t);
    return r === 1 ? this.fixedWindowCT(t, n, i) : this.wnafCachedCT(this.getWnafPrecomputes(r, t, i, s), n);
  }
  mulCT(t, n, i) {
    return this.validateMulInput(t, n), this.runCT(t, n, this.bits, i);
  }
  mulCTBlinded(t, n, i) {
    if (this.validateMulInput(t, n), this.randomBytes === void 0)
      throw new Error("randomBytes is required for scalar blinding");
    const s = this.Point.Fn.BITS + Ye, r = this.randomBytes(ce);
    if (!Te(r) || r.length !== ce)
      throw new Error("randomBytes returned invalid byte array");
    r[0] = r[0] & 63 | 128;
    const o = n + Pn(r) * this.Point.Fn.ORDER;
    return this.runCT(t, o, s, i);
  }
  /**
   * Constant-time multiplication `n*point` for an un-precomputed point, via a small fixed window.
   * A cached wNAF table only pays off when reused; a flat 2^FW_WINDOW table (`size-1` adds) is
   * far cheaper to build for a single use. The point-operation sequence is independent of `n`:
   * build the table, then per window exactly FW_WINDOW doublings, a data-oblivious scan over
   * every table entry, and one addition (adds the identity when the window digit is 0 — never
   * skipped).
   *
   * `n` must be `< 2^bits`. Assumes complete addition (adding the identity costs the same as any
   * add), which holds for the Weierstrass/Edwards point types used here. The table is left in
   * projective form (no normalizeZ): normalizing this small a table costs more than the
   * mixed-add savings it would buy for a single multiply.
   * @returns real point `p`; `f` duplicates it only to match {@link wnafCachedCT}'s return shape
   * (this path needs no fake accumulator — its op-count is already scalar-independent).
   */
  fixedWindowCT(t, n, i) {
    const s = Gs, r = 1 << s, o = Ms(s), c = new Array(r);
    c[0] = this.ZERO;
    for (let h = 1; h < r; h++)
      c[h] = c[h - 1].add(t);
    const a = Math.ceil(i / s);
    let l = this.ZERO;
    for (let h = a - 1; h >= 0; h--) {
      if (h !== a - 1)
        for (let y = 0; y < s; y++)
          l = l.double();
      const u = Number(n >> BigInt(h * s) & o);
      let d = c[0];
      for (let y = 1; y < r; y++)
        d = y === u ? c[y] : d;
      l = l.add(d);
    }
    return { p: l, f: l };
  }
  shouldBlind(t, n) {
    return this.randomBytes === void 0 ? !1 : n === Mt ? !0 : t !== this.BASE ? !1 : (this.baseCanBeBlinded === void 0 && (this.baseCanBeBlinded = this.mulUnsafe(this.BASE, this.Point.Fn.ORDER).is0()), this.baseCanBeBlinded);
  }
  mulSecret(t, n, i, s) {
    return this.shouldBlind(t, i) ? this.mulCTBlinded(t, n, s) : this.mulCT(t, n, s);
  }
  mulUnsafe(t, n, i) {
    if (this.assertPoint(t), !gt(n))
      throw new Error("invalid scalar");
    const s = ae(t);
    if (s === 1 || n >= this.Point.Fn.ORDER)
      return oi(this.Point, [t], [n], !0);
    const r = this.getWnafPrecomputes(s, t, this.bits, i);
    return this.wnafCachedCT(r, n).p;
  }
  // Remembers the window size used for precomputed wNAF multiplication of the given point
  // and drops any previously built tables. Usually only the base point is precomputed.
  // W=1 resets the point to the un-precomputed (table-less) paths.
  // W is additionally capped so tables stay under ~2 GiB ({@link TABLE_BYTES_MAX}).
  setWindowSize(t, n) {
    this.assertPoint(t), Xs(n, this.bits);
    const i = Math.ceil((this.bits + Ye) / n) + 1;
    Js(i * 2 ** (n - 1), this.Point.Fp.BYTES), Wn.set(t, n), this.wnafPrecomputes.delete(t);
  }
  // True when a window size is set: tables themselves are built lazily on first multiply.
  hasWindowSize(t) {
    return ae(t) !== 1;
  }
}
function oi(e, t, n, i = !1) {
  if (ne(e), zn(t, e), rt(i, "allowOversized"), ti(n, e.Fn, i ? e.Fn.ORDER ** Vs : void 0), t.length !== n.length)
    throw new Error("arrays of points and scalars must have equal length");
  const s = t.map((o) => ei(o, 4)), r = n.map((o) => ni(o, 4));
  return ii(e.ZERO, s, r);
}
function Je(e, t, n) {
  if (t) {
    if (t.ORDER !== e)
      throw new Error("Field.ORDER must match order: Fp == p, Fn == n");
    return Dt(t), t;
  } else
    return xe(e, { isLE: n });
}
function ci(e, t, n = {}, i) {
  if (i === void 0 && (i = e === "edwards"), !t || typeof t != "object")
    throw new Error(`expected valid ${e} CURVE object`);
  lt(n);
  const s = "d", r = {};
  for (const a of ["p", "n", "h", "Gx", "Gy", "a", s]) {
    const l = k(t, a);
    l !== void 0 && (r[a] = l);
  }
  for (const a of ["p", "n", "h"]) {
    const l = r[a];
    if (!(gt(l) && l !== Ae))
      throw new Error(`CURVE.${a} must be positive bigint`);
  }
  const o = Je(r.p, k(n, "Fp"), i), c = Je(r.n, k(n, "Fn"), i);
  for (const a of ["Gx", "Gy", "a", s])
    if (!o.isValid(r[a]))
      throw new Error(`CURVE.${a} must be valid field element of CURVE.Fp`);
  return t = Object.freeze({ ...t, ...r }), { CURVE: t, Fp: o, Fn: c };
}
function Zn(e, t) {
  return function(i) {
    const s = e(i);
    return { secretKey: s, publicKey: t(s) };
  };
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
const Kt = /* @__PURE__ */ BigInt(0), xt = /* @__PURE__ */ BigInt(1), Nt = /* @__PURE__ */ BigInt(2), ai = /* @__PURE__ */ BigInt(4), Qe = /* @__PURE__ */ BigInt(8);
function li(e, t, n, i) {
  const s = e.sqr(n), r = e.sqr(i), o = e.add(e.mul(t.a, s), r), c = e.add(e.ONE, e.mul(t.d, e.mul(s, r)));
  return e.eql(o, c);
}
function hi(e, t = {}) {
  lt(t, {}, { FpFnLE: "boolean" }, "extraOpts");
  const n = t, i = ci("edwards", e, n, k(n, "FpFnLE")), { Fp: s, Fn: r } = i;
  let o = i.CURVE;
  const { h: c } = o;
  if (Qt(s, o.a) !== 1)
    throw new Error("edwards: CURVE.a must be a square in Fp for complete addition formulas");
  if (Qt(s, o.d) !== -1)
    throw new Error("edwards: CURVE.d must be a non-square in Fp for complete addition formulas");
  lt(n, {}, { uvRatio: "function", randomBytes: "function" });
  const a = k(n, "randomBytes") ?? Be, l = k(n, "uvRatio"), h = Nt << BigInt(s.BYTES * 8) - xt;
  if (!s.isLE)
    throw new RangeError("edwards: Fp must be little-endian");
  if (s.ORDER >= h >> xt)
    throw new RangeError("edwards: Fp needs a spare top bit for the sign of x, use wider Fp");
  function u(E) {
    if (!s.isOdd)
      throw new Error("Field does not have .isOdd()");
    return s.isOdd(E);
  }
  const d = l === void 0 ? (E, w) => {
    try {
      return { isValid: !0, value: s.sqrt(s.div(E, w)) };
    } catch {
      return { isValid: !1, value: Kt };
    }
  } : l;
  if (!li(s, o, o.Gx, o.Gy))
    throw new Error("bad curve params: generator point");
  const y = s.eql(o.a, s.neg(s.ONE)) ? (E) => s.neg(E) : s.eql(o.a, s.ONE) ? (E) => E : (E) => s.mul(o.a, E);
  function B(E, w, m = !1) {
    const v = m ? xt : Kt;
    return Lt("coordinate " + E, w, v, s.ORDER), w;
  }
  function R(E) {
    if (!(E instanceof b))
      throw new Error("EdwardsPoint expected");
  }
  class b {
    static BASE = new b(o.Gx, o.Gy, s.ONE, s.mul(o.Gx, o.Gy));
    static ZERO = new b(s.ZERO, s.ONE, s.ONE, s.ZERO);
    static Fp = s;
    static Fn = r;
    X;
    Y;
    Z;
    T;
    constructor(w, m, v, D) {
      this.X = B("x", w), this.Y = B("y", m), this.Z = B("z", v, !0), this.T = B("t", D), Object.freeze(this);
    }
    static CURVE() {
      return o;
    }
    /**
     * Create one extended Edwards point from affine coordinates.
     * Does NOT validate that the point is on-curve or torsion-free.
     * Use `.assertValidity()` on adversarial inputs.
     */
    static fromAffine(w) {
      if (w instanceof b)
        throw new Error("extended point not allowed");
      const { x: m, y: v } = w || {};
      return B("x", m), B("y", v), new b(m, v, s.ONE, s.mul(m, v));
    }
    // Uses algo from RFC8032 5.1.3.
    static fromBytes(w, m = !1) {
      const v = s.BYTES, { a: D, d: C } = o;
      w = st(W(w, v, "point")), rt(m, "zip215");
      const U = st(w), O = w[v - 1];
      U[v - 1] = O & -129;
      const A = Bt(U), H = m ? h : s.ORDER;
      Lt("point.y", A, Kt, H);
      const M = s.sqr(A), K = s.sub(M, s.ONE), $ = s.sub(s.mulN(C, M), D);
      let { isValid: f, value: g } = d(K, $);
      if (!f)
        throw new RangeError("bad point: invalid y coordinate");
      const T = u(g), I = (O & 128) !== 0;
      if (!m && s.is0(g) && I)
        throw new RangeError("bad point: x=0 and x_0=1");
      return I !== T && (g = s.neg(g)), b.fromAffine({ x: g, y: m ? s.create(A) : A });
    }
    static fromHex(w, m = !1) {
      return b.fromBytes(ks(w), m);
    }
    get x() {
      return this.toAffine().x;
    }
    get y() {
      return this.toAffine().y;
    }
    precompute(w = 6, m = !0) {
      return rt(m, "isLazy"), S.setWindowSize(this, w), m || this.multiply(Nt), this;
    }
    // Useful in fromAffine() - not for fromBytes(), which always created valid points.
    assertValidity() {
      const w = this, { a: m, d: v } = o;
      if (w.is0())
        throw new RangeError("bad point: ZERO");
      const { X: D, Y: C, Z: U, T: O } = w, A = s.sqr(D), H = s.sqr(C), M = s.sqr(U), K = s.sqr(M), $ = s.mul(A, m), f = s.mul(s.add($, H), M), g = s.add(K, s.mul(v, s.mul(A, H)));
      if (!s.eql(f, g))
        throw new RangeError("bad point: equation left != right (1)");
      const T = s.mul(D, C), I = s.mul(U, O);
      if (!s.eql(T, I))
        throw new RangeError("bad point: equation left != right (2)");
    }
    // Compare one point to another.
    equals(w) {
      R(w);
      const { X: m, Y: v, Z: D } = this, { X: C, Y: U, Z: O } = w, A = s.mul(m, O), H = s.mul(C, D), M = s.mul(v, O), K = s.mul(U, D);
      return s.eql(A, H) && s.eql(M, K);
    }
    is0() {
      return this.equals(b.ZERO);
    }
    negate() {
      return new b(s.neg(this.X), this.Y, this.Z, s.neg(this.T));
    }
    // Fast algo for doubling Extended Point.
    // https://hyperelliptic.org/EFD/g1p/auto-twisted-extended.html#doubling-dbl-2008-hwcd
    // Cost: 4M + 4S + 1*a + 6add + 1*2.
    double() {
      const { X: w, Y: m, Z: v } = this, D = s.sqr(w), C = s.sqr(m), U = s.mul(s.sqr(v), Nt), O = y(D), A = s.addN(w, m), H = s.sub(s.subN(s.sqr(A), D), C), M = s.addN(O, C), K = s.subN(M, U), $ = s.subN(O, C), f = s.mul(H, K), g = s.mul(M, $), T = s.mul(H, $), I = s.mul(K, M);
      return new b(f, g, I, T);
    }
    // Fast algo for adding 2 Extended Points.
    // https://hyperelliptic.org/EFD/g1p/auto-twisted-extended.html#addition-add-2008-hwcd
    // Cost: 9M + 1*a + 1*d + 7add.
    add(w) {
      R(w);
      const { d: m } = o, { X: v, Y: D, Z: C, T: U } = this, { X: O, Y: A, Z: H, T: M } = w, K = s.mul(v, O), $ = s.mul(D, A), f = s.mul(s.mulN(U, m), M), g = s.mul(C, H), T = s.sub(s.subN(s.mulN(s.addN(v, D), s.addN(O, A)), K), $), I = s.subN(g, f), _ = s.addN(g, f), F = s.sub($, y(K)), N = s.mul(T, I), q = s.mul(_, F), Z = s.mul(T, F), tt = s.mul(I, _);
      return new b(N, q, tt, Z);
    }
    subtract(w) {
      return R(w), this.add(w.negate());
    }
    // Constant-time multiplication.
    multiply(w) {
      if (!r.isValidNot0(w))
        throw new RangeError("invalid scalar: expected 1 <= sc < curve.n");
      const { p: m, f: v } = S.mulSecret(this, w, c, x);
      return x([m, v])[0];
    }
    // Non-constant-time multiplication. Uses double-and-add algorithm.
    // It's faster, but should only be used when you don't care about
    // an exposed private key e.g. sig verification.
    // Keeps the same subgroup-scalar contract: 0 is allowed for public-scalar callers, but
    // n and larger values are rejected instead of being reduced mod n to the identity point.
    multiplyUnsafe(w) {
      if (!r.isValid(w))
        throw new RangeError("invalid scalar: expected 0 <= sc < curve.n");
      return w === Kt ? b.ZERO : this.is0() || w === xt ? this : S.mulUnsafe(this, w, x);
    }
    // Checks if point is of small order.
    // If you add something to small order point, you will have "dirty"
    // point with torsion component.
    // Clears cofactor and checks if the result is 0.
    isSmallOrder() {
      return this.clearCofactor().is0();
    }
    // Multiplies point by curve order and checks if the result is 0.
    // Returns `false` is the point is dirty.
    isTorsionFree() {
      return S.mulUnsafe(this, o.n).is0();
    }
    // Converts Extended point to default (x, y) coordinates.
    // Can accept precomputed Z^-1 - for example, from invertBatch.
    toAffine(w) {
      const m = this;
      let v = w;
      if (v != null && typeof v != "bigint")
        throw new TypeError('"invertedZ" expected bigint, got type=' + typeof v);
      const { X: D, Y: C, Z: U } = m, O = m.is0();
      v == null && (v = O ? s.create(Qe) : s.inv(U));
      const A = s.mul(D, v), H = s.mul(C, v), M = s.mul(U, v);
      if (O)
        return { x: s.ZERO, y: s.ONE };
      if (!s.eql(M, s.ONE))
        throw new Error("invZ was invalid");
      return { x: A, y: H };
    }
    clearCofactor() {
      return c === xt ? this : c === Nt ? this.double() : c === ai ? this.double().double() : c === Qe ? this.double().double().double() : this.multiplyUnsafe(c);
    }
    toBytes() {
      const { x: w, y: m } = this.toAffine(), v = s.toBytes(m);
      return v[v.length - 1] |= u(w) ? 128 : 0, v;
    }
    toHex() {
      return _s(this.toBytes());
    }
    toString() {
      return `<Point ${this.is0() ? "ZERO" : this.toHex()}>`;
    }
  }
  const x = (E) => Ys(b, E), S = new ri(b, a);
  return S.bits >= 6 && b.BASE.precompute(6), Object.freeze(b.prototype), Object.freeze(b), b;
}
function ui(e, t, n = {}) {
  if (ne(e), typeof t != "function")
    throw new Error('"hash" function param is required');
  const i = t, s = n;
  lt(s, {}, {
    adjustScalarBytes: "function",
    randomBytes: "function",
    domain: "function",
    prehash: "function",
    zip215: "boolean",
    mapToCurve: "function",
    toMontgomery: "function",
    toMontgomerySecret: "function"
  });
  const r = k(s, "prehash"), { BASE: o, Fp: c, Fn: a } = e;
  if (!a.isLE)
    throw new RangeError("eddsa: Fn must be little-endian");
  const l = i.outputLen, h = 2 * c.BYTES;
  if (l !== void 0 && (we(l, "hash.outputLen"), l !== h))
    throw new Error(`hash.outputLen must be ${h}, got ${l}`);
  const u = k(s, "randomBytes") ?? Be, d = k(s, "toMontgomery"), y = k(s, "toMontgomerySecret"), B = k(s, "adjustScalarBytes"), R = B === void 0 ? (f) => f : B, b = k(s, "domain"), x = b === void 0 ? (f, g, T) => {
    if (rt(T, "phflag"), g.length || T)
      throw new Error("Contexts/pre-hash are not supported");
    return f;
  } : b;
  function S(f) {
    return a.create(Bt(f));
  }
  function E(f) {
    const g = A.secretKey;
    W(f, A.secretKey, "secretKey");
    const T = W(i(f), 2 * g, "hashedSecretKey"), I = R(T.slice(0, g)), _ = T.slice(g, 2 * g), F = S(I);
    return { head: I, prefix: _, scalar: F };
  }
  function w(f) {
    const { head: g, prefix: T, scalar: I } = E(f), _ = o.multiply(I), F = _.toBytes();
    return { head: g, prefix: T, scalar: I, point: _, pointBytes: F };
  }
  function m(f) {
    return w(f).pointBytes;
  }
  function v(f = Uint8Array.of(), ...g) {
    const T = ze(...g);
    return S(i(x(T, W(f, void 0, "context"), !!r)));
  }
  function D(f, g, T = {}) {
    lt(T, {}, {}, "options"), f = st(W(f, void 0, "message"));
    let I = k(T, "context");
    I !== void 0 && (I = st(W(I, void 0, "context"))), r && (f = r(f));
    const { prefix: _, scalar: F, pointBytes: N } = w(g), q = v(I, _, f), Z = o.multiply(q).toBytes(), tt = v(I, Z, N, f), bt = a.create(q + tt * F);
    if (!a.isValid(bt))
      throw new Error("sign failed: invalid s");
    const et = ze(Z, a.toBytes(bt));
    return W(et, A.signature, "result");
  }
  const C = {
    zip215: k(s, "zip215")
  };
  function U(f, g, T, I = C) {
    lt(I);
    const _ = k(I, "context"), F = k(I, "zip215"), N = F === void 0 ? !!C.zip215 : F, q = A.signature;
    f = st(W(f, q, "signature")), g = W(g, void 0, "message"), T = st(W(T, A.publicKey, "publicKey")), N !== void 0 && rt(N, "zip215"), x(Uint8Array.of(), _ === void 0 ? Uint8Array.of() : W(_, void 0, "context"), !!r), r && (g = r(g));
    const Z = q / 2, tt = f.subarray(0, Z), bt = Bt(f.subarray(Z, q));
    let et, St, Et;
    try {
      et = e.fromBytes(T, N), St = e.fromBytes(tt, N), Et = o.multiplyUnsafe(bt);
    } catch {
      return !1;
    }
    if (!N && et.isSmallOrder())
      return !1;
    const It = v(_, tt, T, g);
    return St.add(et.multiplyUnsafe(It)).subtract(Et).clearCofactor().is0();
  }
  const O = c.BYTES, A = {
    secretKey: O,
    publicKey: O,
    signature: 2 * O,
    seed: O
  };
  function H(f) {
    return f = f === void 0 ? u(A.seed) : f, W(f, A.seed, "seed");
  }
  function M(f) {
    return Te(f) && f.length === A.secretKey;
  }
  function K(f, g) {
    g !== void 0 && rt(g, "zip215");
    try {
      return !!e.fromBytes(f, g === void 0 ? C.zip215 : g);
    } catch {
      return !1;
    }
  }
  const $ = {
    getExtendedPublicKey: w,
    randomSecretKey: H,
    isValidSecretKey: M,
    isValidPublicKey: K,
    /** Converts an Edwards public key to a companion Montgomery public key. */
    toMontgomery(f) {
      if (d === void 0)
        throw new Error("Montgomery conversion is not supported for this curve");
      return d(e.fromBytes(f));
    },
    toMontgomerySecret(f) {
      if (y === void 0)
        throw new Error("Montgomery conversion is not supported for this curve");
      return y(f);
    }
  };
  return Object.freeze(A), Object.freeze($), Object.freeze({
    keygen: Zn(H, m),
    getPublicKey: m,
    sign: D,
    verify: U,
    utils: $,
    Point: e,
    lengths: A
  });
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
const ht = /* @__PURE__ */ BigInt(0), V = /* @__PURE__ */ BigInt(1), $t = /* @__PURE__ */ BigInt(2);
function tn(e, t) {
  return e + t - (t >> V << V);
}
function fi(e) {
  const t = BigInt(6) * e;
  return (n, i, s) => {
    const r = i + s, c = ((t + s - i) * n + i) % e;
    return { x_2: c, x_3: r - c };
  };
}
function di(e) {
  lt(e, {
    P: "bigint",
    type: "string",
    adjustScalarBytes: "function",
    powPminus2: "function"
  }, {
    randomBytes: "function",
    scalarMultBase: "function"
  });
  const t = e;
  return Object.freeze({
    ...t,
    P: t.P,
    type: t.type,
    adjustScalarBytes: t.adjustScalarBytes,
    powPminus2: t.powPminus2,
    randomBytes: k(t, "randomBytes"),
    scalarMultBase: k(t, "scalarMultBase")
  });
}
function pi(e) {
  const t = di(e), { P: n, type: i, adjustScalarBytes: s, powPminus2: r, randomBytes: o } = t, c = t.scalarMultBase, a = i === "x25519";
  if (!a && i !== "x448")
    throw new Error("invalid type");
  const l = o === void 0 ? Be : o, h = a ? 255 : 448, u = fi(n), d = a ? 32 : 56, y = BigInt(a ? 9 : 5), B = BigInt(a ? 121665 : 39081), R = a ? $t ** BigInt(254) : $t ** BigInt(447), b = a ? BigInt(8) * ($t ** BigInt(251) - V) : BigInt(4) * ($t ** BigInt(445) - V), x = R + b + V, S = (f) => L(f, n), E = w(y);
  function w(f) {
    return Mn(S(f), d);
  }
  function m(f) {
    const g = st(W(f, d, "uCoordinate"));
    return a && (g[31] &= 127), S(Bt(g));
  }
  function v(f) {
    return Bt(s(st(W(f, d, "scalar"))));
  }
  const D = new Set(a ? [
    ht,
    V,
    n - V,
    BigInt("325606250916557431795983626356110631294008115727848805560023387167927233504"),
    BigInt("39382357235489614581723060781553021112529911719440698176882885853963445705823")
  ] : [ht, V, n - V]);
  function C(f, g) {
    const T = m(g);
    if (D.has(T))
      throw new Error("invalid private or public key received");
    const I = H(T, v(f));
    if (I === ht)
      throw new Error("invalid private or public key received");
    return w(I);
  }
  function U(f) {
    if (c === void 0)
      return C(f, E);
    const g = v(f);
    Lt("scalar", g, R, x);
    const T = S(c(g));
    if (T === ht)
      throw new Error("invalid private or public key received");
    return w(T);
  }
  const O = U, A = C;
  function H(f, g) {
    Lt("u", f, ht, n), Lt("scalar", g, R, x);
    const T = g, I = n + f;
    let _ = V, F = ht, N = f, q = V;
    const Z = T ^ T >> V;
    for (let et = BigInt(h - 1); et >= ht; et--) {
      const St = tn(n, Z >> et);
      ({ x_2: _, x_3: N } = u(St, _, N)), { x_2: F, x_3: q } = u(St, F, q);
      const Et = _ + F, It = S(Et * Et), Ht = _ - F, ie = S(Ht * Ht), Le = It - ie, Jn = N + q, Qn = N - q, Pe = S(Qn * Et), De = S(Jn * Ht), Me = Pe + De, Ue = Pe - De;
      N = S(Me * Me), q = S(I * S(Ue * Ue)), _ = S(It * ie), F = S(Le * (It + S(B * Le)));
    }
    const tt = tn(n, T);
    ({ x_2: _, x_3: N } = u(tt, _, N)), { x_2: F, x_3: q } = u(tt, F, q);
    const bt = r(F);
    return S(_ * bt);
  }
  const M = {
    secretKey: d,
    publicKey: d,
    seed: d
  }, K = (f) => (f = f === void 0 ? l(d) : f, W(f, M.seed, "seed"), f), $ = { randomSecretKey: K };
  return Object.freeze(M), Object.freeze($), Object.freeze({
    keygen: Zn(K, O),
    getSharedSecret: A,
    getPublicKey: O,
    scalarMult: C,
    scalarMultBase: U,
    utils: $,
    GuBytes: E.slice(),
    lengths: M
  });
}
/*! noble-curves - MIT License (c) 2022 Paul Miller (paulmillr.com) */
const en = /* @__PURE__ */ BigInt(0), ye = /* @__PURE__ */ BigInt(1), nn = /* @__PURE__ */ BigInt(2), wi = /* @__PURE__ */ BigInt(3), yi = /* @__PURE__ */ BigInt(5), gi = /* @__PURE__ */ BigInt(8), se = /* @__PURE__ */ BigInt("0x7fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffed"), mi = {
  p: se,
  n: BigInt("0x1000000000000000000000000000000014def9dea2f79cd65812631a5cf5d3ed"),
  h: gi,
  a: BigInt("0x7fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffec"),
  d: BigInt("0x52036cee2b6ffe738cc740797779e89800700a4d4141d8ab75eb4dca135978a3"),
  Gx: BigInt("0x216936d3cd6e53fec0a4e231fdd6dc5c692cc7609525a7b2c9562d608f25d51a"),
  Gy: BigInt("0x6666666666666666666666666666666666666666666666666666666666666658")
};
function Vn(e) {
  const t = BigInt(10), n = BigInt(20), i = BigInt(40), s = BigInt(80), r = se, c = e * e % r * e % r, a = G(c, nn, r) * c % r, l = G(a, ye, r) * e % r, h = G(l, yi, r) * l % r, u = G(h, t, r) * h % r, d = G(u, n, r) * u % r, y = G(d, i, r) * d % r, B = G(y, s, r) * y % r, R = G(B, s, r) * y % r, b = G(R, t, r) * h % r;
  return { pow_p_5_8: G(b, nn, r) * e % r, b2: c };
}
function Oe(e) {
  return e[0] &= 248, e[31] &= 127, e[31] |= 64, e;
}
const sn = /* @__PURE__ */ BigInt("19681161376707505956807079304988542015446066515923890162744021073123829784752");
function bi(e, t) {
  const n = se, i = L(t * t * t, n), s = L(i * i * t, n), r = Vn(e * s).pow_p_5_8;
  let o = L(e * i * r, n);
  const c = L(t * o * o, n), a = o, l = L(o * sn, n), h = c === e, u = c === L(-e, n), d = c === L(-e * sn, n);
  return h && (o = a), (u || d) && (o = l), zs(o, n) && (o = L(-o, n)), { isValid: h || u, value: o };
}
const Ut = /* @__PURE__ */ hi(mi, { uvRatio: bi }), rn = Ut.Fp;
function Ei(e) {
  const { y: t } = e;
  return rn.toBytes(rn.div(ye + t, ye - t));
}
function vi(e) {
  const t = Ut.Fp.BYTES;
  return Q(e, t), Oe(On(e.subarray(0, t))).slice(0, t);
}
function Ti(e) {
  return ui(Ut, On, Object.assign({ adjustScalarBytes: Oe, toMontgomery: Ei, toMontgomerySecret: vi, zip215: !0 }, e));
}
const Ft = /* @__PURE__ */ Ti({}), on = /* @__PURE__ */ (() => {
  const e = se, t = (n) => {
    const { pow_p_5_8: i, b2: s } = Vn(n);
    return L(G(i, wi, e) * s, e);
  };
  return pi({
    P: e,
    type: "x25519",
    powPminus2: t,
    adjustScalarBytes: Oe,
    // ~3x faster fixed-base: [k]B on the birationally-equivalent Edwards curve using cached
    // base tables, mapped back via u = (1+y)/(1-y) = (Z+Y)/(Z-Y) with one Fermat inversion.
    // Same construction as libsodium's crypto_scalarmult_curve25519_base.
    scalarMultBase: (n) => {
      const i = L(n, Ut.Fn.ORDER);
      if (i === en)
        return en;
      const s = Ut.BASE.multiply(i);
      return L((s.Z + s.Y) * t(L(s.Z - s.Y, e)), e);
    }
  });
})();
function Bi() {
  const e = de(32), t = Ft.getPublicKey(e);
  return {
    seed: e,
    publicKey: t,
    deviceCode: _n(t),
    publicKeyBase64Url: ss(t),
    publicKeyBase64: fn(t),
    sign(n) {
      return Ft.sign(n, e);
    }
  };
}
function cn(e, t, n) {
  try {
    return Ft.verify(n, t, e);
  } catch {
    return !1;
  }
}
class an {
  oHash;
  iHash;
  blockLen;
  outputLen;
  canXOF = !1;
  finished = !1;
  destroyed = !1;
  constructor(t, n) {
    if (Ee(t), Q(n, void 0, "key"), this.iHash = t.create(), typeof this.iHash.update != "function")
      throw new Error("expected Hash instance");
    this.blockLen = this.iHash.blockLen, this.outputLen = this.iHash.outputLen;
    const i = this.blockLen, s = new Uint8Array(i);
    let r, o;
    try {
      if (n.length > i) {
        const c = t.create();
        try {
          r = new Uint8Array(be(c.outputLen)), c.update(n).digestInto(r);
        } finally {
          c.destroy();
        }
      }
      s.set(r ?? n);
      for (let c = 0; c < s.length; c++)
        s[c] ^= 54;
      this.iHash.update(s), this.oHash = o = t.create();
      for (let c = 0; c < s.length; c++)
        s[c] ^= 106;
      o.update(s);
    } catch (c) {
      throw this.iHash.destroy(), o?.destroy(), c;
    } finally {
      it(s), r && it(r);
    }
  }
  update(t) {
    return _t(this), this.iHash.update(t), this;
  }
  digestInto(t) {
    _t(this), yn(t, this), this.finished = !0;
    const n = t.subarray(0, this.outputLen);
    this.iHash.digestInto(n), this.oHash.update(n), this.oHash.digestInto(n), this.destroy();
  }
  digest() {
    return _t(this), ps(this);
  }
  _cloneInto(t) {
    const n = t;
    t ||= Object.create(Object.getPrototypeOf(this), {});
    const { oHash: i, iHash: s, finished: r, destroyed: o, blockLen: c, outputLen: a, canXOF: l } = this;
    return t = t, t.finished = r, t.destroyed = o, t.blockLen = c, t.outputLen = a, t.canXOF = l, t.oHash = i._cloneInto(n?.oHash), t.iHash = s._cloneInto(n?.iHash), t;
  }
  clone() {
    return this._cloneInto();
  }
  destroy() {
    this.destroyed = !0, this.oHash.destroy(), this.iHash.destroy();
  }
}
const Ce = /* @__PURE__ */ (() => {
  const e = ((t, n, i) => ds(new an(t, n), i));
  return e.create = (t, n) => new an(t, n), e;
})();
function Si(e, t, n) {
  return Ee(e), n === void 0 && (n = new Uint8Array(e.outputLen)), Ce(e, n, t);
}
const At = /* @__PURE__ */ Uint8Array.of(0), Ii = /* @__PURE__ */ Uint8Array.of();
function ut(e, t, n, i = 32, s) {
  Ee(e), X(i, "length"), Q(t, void 0, "prk");
  const r = e.outputLen;
  if (t.length < r)
    throw new Error('"prk" must be at least HashLen octets');
  if (i > 255 * r)
    throw new Error("Length must be <= 255*HashLen");
  const o = Math.ceil(i / r);
  if (n === void 0 ? n = Ii : Q(n, void 0, "info"), !o)
    return new Uint8Array();
  const c = new Uint8Array(o * r), { iHash: a, oHash: l } = Ce.create(e, t), h = new Uint8Array(r), u = o > 1 ? e.create() : void 0;
  for (let y = 0; y < o - 1; y++) {
    At[0] = y + 1;
    const B = a._cloneInto(u);
    y && B.update(h), B.update(n).update(At).digestInto(h), l._cloneInto(u).update(h).digestInto(h), c.set(h, r * y);
  }
  if (At[0] = o, o > 1 && a.update(h), a.update(n).update(At).digestInto(h), l.update(h).digestInto(h), c.set(h, r * (o - 1)), a.destroy(), l.destroy(), u?.destroy(), h !== c && it(h), it(At), i === c.length)
    return c;
  const d = c.slice(0, i);
  return it(c), d;
}
const qt = 2, j = 32, ln = 32, jt = 64, zt = ot("ND-HS/2\0"), Ri = ot("nd/hs2/finished"), ft = 42, Ot = 16;
class p extends Error {
  code;
  constructor(t, n) {
    super(n), this.name = "KernelProtocolError", this.code = t;
  }
}
function J(e, t) {
  const n = new Uint8Array(3 + t.length);
  return n[0] = e, ge(n, 1, t.length), n.set(t, 3), n;
}
function xi(e) {
  if (e.length < 3)
    throw new p(1016, "握手消息被截断。");
  const t = me(e, 1);
  if (e.length !== 3 + t)
    throw new p(1016, "握手消息长度不匹配。");
  const n = e[0];
  if (n < 1 || n > 5)
    throw new p(1016, "未知握手消息类型。");
  return { type: n, body: e.slice(3) };
}
function Wt(e, t, n) {
  return ct(e, ot(t), new Uint8Array([0]), n);
}
function Zt(e, t) {
  return Ce(Y, e, ct(Ri, t));
}
class Ai {
  constructor(t = 1024) {
    this.size = t, this.bits = new Uint8Array(t);
  }
  bits;
  highest = 0n;
  hasValue = !1;
  wouldAccept(t) {
    if (!this.hasValue || t > this.highest)
      return !0;
    const n = this.highest - t;
    return n >= BigInt(this.size) ? !1 : this.bits[Number(n)] === 0;
  }
  tryAccept(t) {
    if (!this.hasValue)
      return this.hasValue = !0, this.highest = t, this.bits[0] = 1, !0;
    if (t > this.highest) {
      const s = Number(t - this.highest);
      return s >= this.size ? this.bits.fill(0) : (this.bits.copyWithin(s, 0, this.size - s), this.bits.fill(0, 0, s)), this.highest = t, this.bits[0] = 1, !0;
    }
    const n = this.highest - t;
    if (n >= BigInt(this.size))
      return !1;
    const i = Number(n);
    return this.bits[i] !== 0 ? !1 : (this.bits[i] = 1, !0);
  }
  reset() {
    this.bits.fill(0), this.highest = 0n, this.hasValue = !1;
  }
}
class Oi {
  sendKey;
  receiveKey;
  sendSalt;
  receiveSalt;
  isInitiator;
  sendCryptoKey = null;
  receiveCryptoKey = null;
  sendSequence = 0n;
  replayWindow = new Ai();
  constructor(t, n, i, s, r) {
    this.isInitiator = r, this.sendKey = r ? t : n, this.receiveKey = r ? n : t, this.sendSalt = r ? i : s, this.receiveSalt = r ? s : i;
  }
  get initiator() {
    return this.isInitiator;
  }
  get sendCounter() {
    return this.sendSequence;
  }
  async encrypt(t, n, i = 0n, s = 0, r = 0) {
    if (n.length > 16777215 - Ot)
      throw new p(1016, "载荷超过安全帧上限。");
    const o = this.sendSequence, c = new Uint8Array(ft);
    c[0] = 78, c[1] = 68, c[2] = 1, c[3] = t & 255, ge(c, 4, r), c[6] = ft, pn(c, 7, n.length + Ot), at(c, 10, i), at(c, 18, o), at(c, 26, BigInt(Math.floor(Ci()))), mt(c, 34, s), mt(c, 38, 0);
    const a = new Uint8Array(12);
    a.set(this.sendSalt, 0), at(a, 4, o);
    const l = await this.getKey("send"), h = new Uint8Array(
      await crypto.subtle.encrypt(
        { name: "AES-GCM", iv: a, additionalData: c, tagLength: Ot * 8 },
        l,
        Ct(n)
      )
    );
    return this.sendSequence++, ct(c, h);
  }
  async decrypt(t) {
    if (t.length < ft)
      throw new p(1016, "安全帧短于头部。");
    if (t[0] !== 78 || t[1] !== 68)
      throw new p(1016, "安全帧魔数无效。");
    if (t[2] !== 1)
      throw new p(1010, "协议版本不匹配。");
    if (t[6] !== ft)
      throw new p(1016, "安全帧头长度无效。");
    const n = t[7] << 16 | t[8] << 8 | t[9];
    if (n < Ot || t.length !== ft + n)
      throw new p(1016, "安全帧长度不匹配。");
    const i = t[3], s = me(t, 4), r = Tt(t, 10), o = Tt(t, 18), c = t[34] * 16777216 + (t[35] << 16 | t[36] << 8 | t[37]);
    if (!this.replayWindow.wouldAccept(o))
      throw new p(1011, "检测到重放或过期帧。");
    const a = new Uint8Array(12);
    a.set(this.receiveSalt, 0), at(a, 4, o);
    const l = t.subarray(0, ft), h = t.subarray(ft);
    let u;
    try {
      const d = await this.getKey("receive");
      u = new Uint8Array(
        await crypto.subtle.decrypt(
          { name: "AES-GCM", iv: a, additionalData: Ct(l), tagLength: Ot * 8 },
          d,
          Ct(h)
        )
      );
    } catch {
      throw new p(1012, "密文校验失败。");
    }
    if (!this.replayWindow.tryAccept(o))
      throw new p(1011, "检测到重放帧。");
    return { type: i, flags: s, sessionId: r, sequence: o, streamId: c, payload: u };
  }
  dispose() {
    this.sendKey.fill(0), this.receiveKey.fill(0), this.sendCryptoKey = null, this.receiveCryptoKey = null;
  }
  async getKey(t) {
    return t === "send" ? (this.sendCryptoKey || (this.sendCryptoKey = await crypto.subtle.importKey(
      "raw",
      Ct(this.sendKey),
      "AES-GCM",
      !1,
      ["encrypt"]
    )), this.sendCryptoKey) : (this.receiveCryptoKey || (this.receiveCryptoKey = await crypto.subtle.importKey(
      "raw",
      Ct(this.receiveKey),
      "AES-GCM",
      !1,
      ["decrypt"]
    )), this.receiveCryptoKey);
  }
}
function Ct(e) {
  return e.slice().buffer;
}
function Ci() {
  return typeof performance < "u" && typeof performance.now == "function" ? Math.floor(performance.now() * 1e3) : Date.now() * 1e3;
}
class te {
  role;
  identity;
  transcript = [];
  ephemeralSecret;
  ephemeralPublic;
  localRandom;
  sharedSecret = null;
  clientRandom = null;
  serverRandom = null;
  peerPublicKeyBytes = null;
  clientFinishedKey = new Uint8Array(0);
  serverFinishedKey = new Uint8Array(0);
  channel = null;
  state = "created";
  sas = null;
  constructor(t, n) {
    this.identity = t, this.role = n, this.ephemeralSecret = de(32), this.ephemeralPublic = on.getPublicKey(this.ephemeralSecret), this.localRandom = de(j);
  }
  static createInitiator(t) {
    return new te(t, "initiator");
  }
  static createResponder(t) {
    return new te(t, "responder");
  }
  get isInitiator() {
    return this.role === "initiator";
  }
  get stateName() {
    return this.state;
  }
  get complete() {
    return this.state === "complete";
  }
  get sasCode() {
    return this.sas;
  }
  get peerPublicKey() {
    return this.peerPublicKeyBytes;
  }
  start() {
    if (this.role !== "initiator")
      throw new p(1016, "只有发起方可以开始握手。");
    if (this.state !== "created")
      throw new p(1016, "握手已经开始。");
    this.clientRandom = this.localRandom;
    const t = new Uint8Array(5 + j + 32 + 32);
    t[0] = qt, mt(t, 1, 0), t.set(this.localRandom, 5), t.set(this.ephemeralPublic, 5 + j), t.set(this.identity.publicKey, 5 + j + 32);
    const n = J(1, t);
    return this.transcript.push(n), this.state = "awaiting_server_hello", n;
  }
  accept(t) {
    try {
      const { type: n, body: i } = xi(t);
      if (this.role === "responder") {
        if ((this.state === "created" || this.state === "awaiting_client_hello") && n === 1)
          return this.acceptClientHello(i);
        if (this.state === "awaiting_client_auth" && n === 3)
          return this.acceptClientAuth(i);
        if (this.state === "awaiting_client_finished" && n === 4)
          return this.acceptClientFinished(i);
      } else {
        if (this.state === "awaiting_server_hello" && n === 2)
          return this.acceptServerHello(i);
        if (this.state === "awaiting_server_finished" && n === 5)
          return this.acceptServerFinished(i);
      }
      throw new p(1012, `状态 ${this.state} 收到意外的握手消息 ${n}。`);
    } catch (n) {
      throw this.state = "failed", n;
    }
  }
  takeChannel() {
    if (!this.channel)
      throw new p(1016, "握手尚未完成。");
    const t = this.channel;
    return this.channel = null, t;
  }
  acceptClientHello(t) {
    const n = 5 + j + 32 + 32;
    if (t.length !== n || t[0] !== qt)
      throw new p(1010, "不支持的 ClientHello。");
    this.clientRandom = t.slice(5, 5 + j);
    const i = t.slice(5 + j, 5 + j + 32);
    this.peerPublicKeyBytes = t.slice(5 + j + 32, 5 + j + 32 + 32);
    const s = J(1, t);
    this.transcript.push(s), this.sharedSecret = this.agree(i), this.serverRandom = this.localRandom;
    const r = 5 + j + 32 + 32, o = new Uint8Array(r + jt);
    o[0] = qt, mt(o, 1, 0), o.set(this.serverRandom, 5), o.set(this.ephemeralPublic, 5 + j), o.set(this.identity.publicKey, 5 + j + 32);
    const c = ct(this.transcriptBytes(), o.subarray(0, r)), a = Ft.sign(
      Wt(zt, "server", c),
      this.identity.seed
    );
    o.set(a, r);
    const l = J(2, o);
    return this.transcript.push(l), this.state = "awaiting_client_auth", { outbound: [l], completed: !1 };
  }
  acceptServerHello(t) {
    const n = 5 + j + 32 + 32;
    if (t.length !== n + jt || t[0] !== qt)
      throw new p(1010, "不支持的 ServerHello。");
    this.serverRandom = t.slice(5, 5 + j);
    const i = t.slice(5 + j, 5 + j + 32);
    this.peerPublicKeyBytes = t.slice(5 + j + 32, n);
    const s = t.slice(n, n + jt), r = ct(this.transcriptBytes(), t.subarray(0, n));
    if (!cn(
      this.peerPublicKeyBytes,
      Wt(zt, "server", r),
      s
    ))
      throw new p(1012, "ServerHello 签名无效。");
    const o = J(2, t);
    this.transcript.push(o), this.sharedSecret = this.agree(i);
    const c = this.transcriptBytes(), a = Ft.sign(
      Wt(zt, "client", c),
      this.identity.seed
    ), l = J(3, a);
    this.transcript.push(l), this.deriveKeys(this.transcriptBytes());
    const h = Zt(this.clientFinishedKey, this.transcriptBytes()), u = J(4, h);
    return this.transcript.push(u), this.state = "awaiting_server_finished", { outbound: [l, u], completed: !1 };
  }
  acceptClientAuth(t) {
    if (t.length !== jt)
      throw new p(1016, "ClientAuth 格式无效。");
    const n = this.transcriptBytes();
    if (!cn(
      this.peerPublicKeyBytes ?? new Uint8Array(),
      Wt(zt, "client", n),
      t
    ))
      throw new p(1012, "ClientAuth 签名无效。");
    const i = J(3, t);
    return this.transcript.push(i), this.deriveKeys(this.transcriptBytes()), this.state = "awaiting_client_finished", { outbound: [], completed: !1 };
  }
  acceptClientFinished(t) {
    if (t.length !== ln)
      throw new p(1016, "ClientFinished 格式无效。");
    const n = Zt(this.clientFinishedKey, this.transcriptBytes());
    if (!Xt(n, t))
      throw new p(1012, "ClientFinished MAC 无效。");
    this.transcript.push(J(4, t));
    const i = Zt(this.serverFinishedKey, this.transcriptBytes()), s = J(5, i);
    return this.transcript.push(s), this.state = "complete", { outbound: [s], completed: !0 };
  }
  acceptServerFinished(t) {
    if (t.length !== ln)
      throw new p(1016, "ServerFinished 格式无效。");
    const n = Zt(this.serverFinishedKey, this.transcriptBytes());
    if (!Xt(n, t))
      throw new p(1012, "ServerFinished MAC 无效。");
    return this.transcript.push(J(5, t)), this.state = "complete", { outbound: [], completed: !0 };
  }
  agree(t) {
    let n;
    try {
      n = on.getSharedSecret(this.ephemeralSecret, t);
    } catch {
      throw new p(1012, "X25519 协商失败。");
    }
    if (os(n))
      throw new p(1012, "X25519 协商产生低阶点。");
    return n;
  }
  deriveKeys(t) {
    if (!this.sharedSecret || !this.clientRandom || !this.serverRandom)
      throw new p(1016, "握手状态不完整。");
    const n = ct(
      ot("NyanDesk-ND-HS-2\0"),
      this.clientRandom,
      this.serverRandom
    ), i = Si(Y, this.sharedSecret, n), s = Y(t), r = (u) => ct(ot(u), s), o = ut(Y, i, r("nd/hs2/c2s\0"), 32), c = ut(Y, i, r("nd/hs2/s2c\0"), 32), a = ut(Y, i, r("nd/hs2/nc\0"), 4), l = ut(Y, i, r("nd/hs2/ns\0"), 4);
    this.clientFinishedKey = ut(Y, i, r("nd/hs2/fc\0"), 32), this.serverFinishedKey = ut(Y, i, r("nd/hs2/fs\0"), 32);
    const h = ut(Y, i, r("nd/hs2/sas\0"), 8);
    this.sas = (Tt(h, 0) % 1000000n).toString().padStart(6, "0"), this.channel = new Oi(
      o,
      c,
      a,
      l,
      this.isInitiator
    ), i.fill(0), this.sharedSecret.fill(0), this.sharedSecret = null;
  }
  transcriptBytes() {
    return ct(...this.transcript);
  }
}
const yt = 42, Gn = 1, hn = "nd/1", _i = 1024 * 1024, nt = {
  Hello: 1,
  Signal: 98,
  Stats: 80,
  Ping: 81,
  Pong: 82,
  Disconnect: 96,
  Error: 127
};
function ki(e, t, n = 0n, i = 0n, s = 0, r = 0) {
  if (t.length > 16777215)
    throw new p(1016, "信令帧超过长度上限。");
  const o = new Uint8Array(yt + t.length);
  return o[0] = 78, o[1] = 68, o[2] = Gn, o[3] = e & 255, ge(o, 4, r), o[6] = yt, pn(o, 7, t.length), at(o, 10, n), at(o, 18, i), at(o, 26, BigInt(Date.now()) * 1000n), mt(o, 34, s), mt(o, 38, 0), o.set(t, yt), o;
}
function Li(e) {
  if (e.length < yt)
    throw new p(1016, "帧短于协议头。");
  if (e[0] !== 78 || e[1] !== 68)
    throw new p(1016, "帧魔数无效。");
  if (e[2] !== Gn)
    throw new p(1010, "协议版本不匹配。");
  if (e[6] !== yt)
    throw new p(1016, "帧头长度无效。");
  const t = rs(e, 7);
  if (e.length !== yt + t)
    throw new p(1016, "帧长度不匹配。");
  return {
    type: e[3],
    flags: me(e, 4),
    sessionId: Tt(e, 10),
    sequence: Tt(e, 18),
    streamId: e[34] * 16777216 + (e[35] << 16 | e[36] << 8 | e[37]),
    payload: e.slice(yt)
  };
}
function le(e, t, n = {}) {
  const i = {
    type: e,
    sentAt: (/* @__PURE__ */ new Date()).toISOString(),
    payload: t,
    ...n
  };
  return ot(JSON.stringify(i));
}
function Pi(e) {
  const t = JSON.parse(ns(e));
  if (!t || typeof t.type != "string" || t.type.length === 0)
    throw new p(1016, "控制消息格式无效。");
  return t;
}
class Di {
  options;
  socket = null;
  sequence = 0n;
  sessionId = 0n;
  sessionIdHex = "";
  opened = !1;
  closed = !1;
  helloPending = null;
  pings = /* @__PURE__ */ new Map();
  pingNonce = 0;
  constructor(t) {
    this.options = t;
  }
  get signalSessionId() {
    return this.sessionIdHex;
  }
  get isOpen() {
    return this.opened && !this.closed;
  }
  async connect(t, n = 1e4) {
    if (this.socket)
      throw new Error("信令连接已创建。");
    const i = this.options.webSocketFactory(t);
    this.socket = i, i.binaryType = "arraybuffer", i.addEventListener("message", (s) => {
      this.handleMessage(s);
    }), i.addEventListener("close", (s) => {
      this.handleClose(s);
    }), i.addEventListener("error", () => {
      this.options.onLog?.("warn", "信令连接发生错误。");
    }), await new Promise((s, r) => {
      let o = !1;
      const c = setTimeout(() => {
        o || (o = !0, r(new p(1013, "信令连接超时。")));
      }, n);
      i.addEventListener("open", () => {
        o || (o = !0, clearTimeout(c), this.opened = !0, s());
      }), i.addEventListener("close", () => {
        o || (o = !0, clearTimeout(c), r(new p(1004, "无法连接信令服务器。")));
      }), i.addEventListener("error", () => {
        o || (o = !0, clearTimeout(c), r(new p(1004, "无法连接信令服务器。")));
      });
    });
  }
  async handshake(t, n, i, s = 1e4) {
    const r = le("signal.hello", {
      protocol: hn,
      deviceCode: t,
      role: n,
      publicKeyBase64: i
    });
    this.sendFrame(nt.Hello, r, 0n);
    const o = await new Promise((c, a) => {
      const l = setTimeout(() => {
        this.helloPending = null, a(new p(1013, "信令握手超时。"));
      }, s);
      this.helloPending = { resolve: c, reject: a, timer: l };
    });
    if (o.protocol !== hn)
      throw new p(1010, "服务器协议版本不兼容。");
    return this.sessionIdHex = o.sessionId, this.sessionId = BigInt(`0x${o.sessionId || "0"}`), o;
  }
  async ping(t = 5e3) {
    const n = this.nextNonce(), i = Date.now(), s = new Promise((r, o) => {
      const c = setTimeout(() => {
        this.pings.delete(n), o(new p(1013, "信令心跳超时。"));
      }, t);
      this.pings.set(n, { resolve: r, reject: o, timer: c, sentAt: i });
    });
    return this.sendFrame(
      nt.Ping,
      le("signal.ping", { nonce: n })
    ), s;
  }
  sendPeer(t, n, i, s) {
    const r = le("signal.peer", {
      kind: n,
      body: i,
      targetDeviceCode: t,
      sessionId: s ?? null
    });
    this.sendFrame(nt.Signal, r);
  }
  sendDisconnect() {
    if (!(!this.socket || !this.opened || this.closed))
      try {
        this.sendFrame(nt.Disconnect, new Uint8Array(0));
      } catch {
      }
  }
  close() {
    if (this.closed)
      return;
    this.closed = !0, this.opened = !1, this.rejectPending(new p(1004, "信令连接已关闭。"));
    const t = this.socket;
    if (t)
      try {
        t.close(1e3, "bye");
      } catch {
      }
  }
  sendFrame(t, n, i) {
    const s = this.socket;
    if (!s || !this.opened || this.closed)
      throw new p(1004, "信令连接未打开。");
    const r = this.sequence++, o = ki(t, n, i ?? this.sessionId, r);
    s.send(o.slice().buffer);
  }
  async handleMessage(t) {
    try {
      const n = t?.data, i = await Mi(n);
      if (!i)
        return;
      const s = Li(i);
      if (s.payload.length > _i)
        throw new p(1016, "控制消息超过大小上限。");
      const r = Pi(s.payload);
      if (r.type === "signal.hello_ack") {
        const o = r.payload;
        if (!o || typeof o.sessionId != "string")
          throw new p(1016, "hello_ack 载荷无效。");
        const c = this.helloPending;
        this.helloPending = null, c && (clearTimeout(c.timer), c.resolve(o));
        return;
      }
      if (r.type === "signal.pong") {
        const o = r.payload;
        if (typeof o?.nonce == "number") {
          const c = this.pings.get(o.nonce);
          c && (this.pings.delete(o.nonce), clearTimeout(c.timer), c.resolve(Math.max(0, Date.now() - c.sentAt)));
        }
        return;
      }
      if (r.type === "signal.peer") {
        const o = r.payload;
        o && typeof o.kind == "string" && this.options.onPeer?.(o);
        return;
      }
      if (r.type === "signal.error") {
        const o = r.payload, c = new p(
          typeof o?.code == "number" ? o.code : 1016,
          typeof o?.message == "string" ? o.message : "信令错误。"
        ), a = this.helloPending;
        if (a) {
          this.helloPending = null, clearTimeout(a.timer), a.reject(c);
          return;
        }
        this.options.onError?.(c);
      }
    } catch (n) {
      this.options.onError?.(
        n instanceof p ? n : new p(1016, "无法解析信令帧。")
      );
    }
  }
  handleClose(t) {
    if (this.closed)
      return;
    this.closed = !0, this.opened = !1;
    const n = t?.code;
    this.rejectPending(new p(1004, "信令连接已断开。")), this.options.onClose?.(typeof n == "number" ? `信令连接已断开（${n}）。` : "信令连接已断开。");
  }
  rejectPending(t) {
    if (this.helloPending) {
      const n = this.helloPending;
      this.helloPending = null, clearTimeout(n.timer), n.reject(t);
    }
    for (const n of this.pings.values())
      clearTimeout(n.timer), n.reject(t);
    this.pings.clear();
  }
  nextNonce() {
    return this.pingNonce = (this.pingNonce + 1) % 2147483647, Date.now() * 1e3 + this.pingNonce;
  }
}
async function Mi(e) {
  return e ? e instanceof ArrayBuffer || ArrayBuffer.isView(e) ? wn(e) : typeof Blob < "u" && e instanceof Blob ? new Uint8Array(await e.arrayBuffer()) : typeof e == "string" ? ot(e) : null : null;
}
class Yn {
  kind;
  queue = [];
  waiters = [];
  closed = !1;
  constructor(t) {
    this.kind = t;
  }
  receive() {
    const t = this.queue.shift();
    return t ? Promise.resolve(t) : this.closed ? Promise.resolve(null) : new Promise((n) => {
      this.waiters.push(n);
    });
  }
  pushInbound(t) {
    const n = this.waiters.shift();
    if (n) {
      n(t);
      return;
    }
    this.queue.push(t);
  }
  markClosed() {
    if (!this.closed) {
      this.closed = !0;
      for (const t of this.waiters.splice(0))
        t(null);
    }
  }
}
function Xn(e) {
  return e && (e instanceof ArrayBuffer || ArrayBuffer.isView(e)) ? wn(e) : null;
}
class _e extends Yn {
  socket;
  constructor(t, n) {
    super(n), this.socket = t, t.binaryType = "arraybuffer", t.addEventListener("message", (i) => {
      const s = Xn(i?.data);
      s && this.pushInbound(s.slice());
    }), t.addEventListener("close", () => this.markClosed()), t.addEventListener("error", () => this.markClosed());
  }
  static async connect(t, n, i, s = 1e4) {
    const r = n(t), o = new _e(r, i);
    try {
      await new Promise((c, a) => {
        let l = !1;
        const h = setTimeout(() => {
          l || (l = !0, a(new p(1013, "数据通道连接超时。")));
        }, s);
        r.addEventListener("open", () => {
          l || (l = !0, clearTimeout(h), c());
        }), r.addEventListener("close", () => {
          l || (l = !0, clearTimeout(h), a(new p(1004, "数据通道连接已关闭。")));
        }), r.addEventListener("error", () => {
          l || (l = !0, clearTimeout(h), a(new p(1004, "无法连接数据通道。")));
        });
      });
    } catch (c) {
      throw await o.close(), c;
    }
    return o;
  }
  async send(t) {
    if (this.closed || this.socket.readyState !== 1)
      throw new p(1004, "数据通道未打开。");
    this.socket.send(t.slice().buffer);
  }
  async close() {
    if (!this.closed) {
      this.markClosed();
      try {
        this.socket.close(1e3, "bye");
      } catch {
      }
    }
  }
}
class Ui extends Yn {
  channel;
  constructor(t) {
    super("webrtc/datachannel"), this.channel = t, t.binaryType = "arraybuffer", t.addEventListener("message", (n) => {
      const i = Xn(n?.data);
      i && this.pushInbound(i.slice());
    }), t.addEventListener("close", () => this.markClosed()), t.addEventListener("error", () => this.markClosed());
  }
  async send(t) {
    if (this.closed || this.channel.readyState !== "open")
      throw new p(1004, "WebRTC 数据通道未打开。");
    this.channel.send(t.slice().buffer);
  }
  async close() {
    if (!this.closed) {
      this.markClosed();
      try {
        this.channel.close();
      } catch {
      }
    }
  }
}
class ke {
  offer;
  pc;
  channel;
  transport;
  remoteCandidates = [];
  closed = !1;
  constructor(t, n, i) {
    this.pc = t, this.channel = n, this.offer = i, this.transport = new Ui(n);
  }
  static async create(t) {
    const n = t.peerConnectionFactory !== void 0 ? t.peerConnectionFactory : typeof RTCPeerConnection < "u" ? (r) => new RTCPeerConnection(r) : null;
    if (!n)
      return null;
    const i = n({ iceServers: [] });
    let s;
    try {
      s = i.createDataChannel("nyandesk", { ordered: !0 }), i.addEventListener("icecandidate", (c) => {
        const a = c?.candidate;
        a && t.onCandidate?.({
          candidate: a.candidate,
          sdpMid: a.sdpMid ?? null,
          sdpMLineIndex: a.sdpMLineIndex ?? null,
          usernameFragment: a.usernameFragment ?? null
        });
      });
      const r = await i.createOffer();
      await i.setLocalDescription(r), await Fi(i, t.gatherTimeoutMs ?? 1200);
      const o = i.localDescription ?? r;
      return new ke(i, s, { type: o.type, sdp: o.sdp });
    } catch (r) {
      try {
        i.close();
      } catch {
      }
      throw r;
    }
  }
  get messageTransport() {
    return this.transport;
  }
  async applyAnswer(t) {
    if (this.closed)
      throw new p(1004, "直连已关闭。");
    await this.pc.setRemoteDescription({ type: t.type || "answer", sdp: t.sdp });
    for (const n of this.remoteCandidates.splice(0))
      await this.pc.addIceCandidate(n);
  }
  async addRemoteCandidate(t) {
    if (!this.closed) {
      if (!this.pc.remoteDescription) {
        this.remoteCandidates.push(t);
        return;
      }
      try {
        await this.pc.addIceCandidate(t);
      } catch {
      }
    }
  }
  async waitOpen(t = 5e3) {
    if (this.channel.readyState === "open")
      return this.transport;
    if (this.closed)
      throw new p(1004, "直连已关闭。");
    const n = this.pc.connectionState;
    if (n === "failed" || n === "closed")
      throw new p(1004, "直连失败，将回落中继。");
    return await new Promise((i, s) => {
      let r = !1;
      const o = (a) => {
        r || (r = !0, clearTimeout(c), a ? s(a) : i());
      }, c = setTimeout(
        () => o(new p(1013, "直连超时，将回落中继。")),
        t
      );
      this.channel.addEventListener("open", () => o()), this.channel.addEventListener("close", () => o(new p(1004, "直连数据通道已关闭。"))), this.channel.addEventListener("error", () => o(new p(1016, "直连数据通道错误。"))), this.pc.addEventListener("connectionstatechange", () => {
        const a = this.pc.connectionState;
        (a === "failed" || a === "closed") && o(new p(1004, "直连失败，将回落中继。"));
      });
    }), this.transport;
  }
  close() {
    if (!this.closed) {
      this.closed = !0, this.transport.close();
      try {
        this.pc.close();
      } catch {
      }
    }
  }
}
function Fi(e, t) {
  return e.iceGatheringState === "complete" ? Promise.resolve() : new Promise((n) => {
    let i = !1;
    const s = () => {
      i || (i = !0, clearTimeout(r), n());
    }, r = setTimeout(s, t);
    e.addEventListener("icegatheringstatechange", () => {
      e.iceGatheringState === "complete" && s();
    }), e.addEventListener("icecandidate", (o) => {
      o?.candidate || s();
    });
  });
}
const he = ["signaling", "waiting", "connecting", "connected"];
class ue extends Error {
  status;
  code;
  constructor(t, n, i) {
    super(i), this.name = "KernelHttpError", this.status = t, this.code = n;
  }
}
class Hi {
  options;
  listeners = /* @__PURE__ */ new Set();
  snapshot = {
    phase: "idle",
    detail: "未连接",
    hostDeviceCode: "",
    signalingConnected: !1,
    framesSent: 0,
    framesReceived: 0,
    bytesSent: 0,
    bytesReceived: 0
  };
  generation = 0;
  identity = null;
  sessionId = "";
  sessionToken = "";
  controllerDeviceCode = "";
  signal = null;
  direct = null;
  relayTransport = null;
  activeTransport = null;
  channel = null;
  expectedPeerKey = null;
  relayStarting = !1;
  answerApplied = !1;
  closing = !1;
  pingTimer = null;
  pollTimer = null;
  waitTimer = null;
  answerGraceTimer = null;
  keepaliveTimer = null;
  handshakeRetryTimer = null;
  constructor(t = {}) {
    this.options = t;
  }
  getState() {
    return { ...this.snapshot };
  }
  subscribe(t) {
    return this.listeners.add(t), () => {
      this.listeners.delete(t);
    };
  }
  async connect(t) {
    const n = Cs(t.hostDeviceCode);
    if (!n)
      throw new Error("设备码无效。");
    if (he.includes(this.snapshot.phase))
      throw new Error("已有进行中的会话。");
    const i = ++this.generation;
    this.resetRuntime(), this.update({
      phase: "signaling",
      detail: "正在建立信令连接",
      hostDeviceCode: n,
      sessionId: void 0,
      controllerDeviceCode: void 0,
      mode: void 0,
      sas: void 0,
      signalingConnected: !1,
      rttMs: void 0,
      framesSent: 0,
      framesReceived: 0,
      bytesSent: 0,
      bytesReceived: 0,
      failureReason: void 0
    });
    try {
      let s = null;
      for (let l = 0; l < 3; l++) {
        const h = Bi();
        this.identity = h;
        try {
          s = await this.createWebSession(
            h,
            n,
            t.permission ?? "control"
          );
          break;
        } catch (u) {
          if (u instanceof ue && u.status === 409 && l < 2)
            continue;
          throw u;
        }
      }
      if (!s)
        throw new Error("无法创建远程会话。");
      if (i !== this.generation)
        return;
      const r = this.identity;
      if (!r)
        throw new Error("缺少会话身份。");
      if (s.controllerDeviceCode && s.controllerDeviceCode !== r.deviceCode)
        throw new Error("服务器返回的控制器身份不匹配。");
      const o = un(s.hostPublicKey);
      if (s.hostPublicKey && !o)
        throw new Error("服务器返回的主机公钥无效。");
      if (o) {
        if (_n(o, s.hostCollisionCounter ?? 0) !== n)
          throw new Error("主机公钥与设备码不匹配。");
        this.expectedPeerKey = o;
      }
      this.sessionId = s.sessionId, this.sessionToken = s.token, this.controllerDeviceCode = s.controllerDeviceCode || r.deviceCode, this.update({
        sessionId: this.sessionId,
        controllerDeviceCode: this.controllerDeviceCode,
        detail: "信令连接中"
      });
      let c = s.signalToken;
      if (c || (c = await this.issueSignalToken(r)), i !== this.generation || (await this.openSignal(i, c, r), i !== this.generation))
        return;
      this.startPingLoop(i);
      const a = await this.createDirectAttempt(i);
      if (i !== this.generation) {
        a?.close();
        return;
      }
      this.direct = a, this.sendPeer("session.request", {
        sessionId: this.sessionId,
        permission: t.permission ?? "control",
        controllerDeviceCode: this.controllerDeviceCode,
        controllerPublicKey: r.publicKeyBase64Url,
        offer: a?.offer ?? null
      }), this.update({ phase: "waiting", detail: "等待对方确认" }), this.startPolling(i), this.waitTimer = setTimeout(() => {
        i === this.generation && this.snapshot.phase === "waiting" && this.failWith("等待对方响应超时。");
      }, this.options.waitTimeoutMs ?? 6e4);
    } catch (s) {
      throw i === this.generation && this.failWith(dt(s)), s;
    }
  }
  async hangup(t = "已挂断") {
    if (!he.includes(this.snapshot.phase) && this.snapshot.phase !== "failed" && this.snapshot.phase !== "disconnected")
      return;
    const i = ++this.generation, s = this.signal, r = this.channel, o = this.activeTransport;
    try {
      s?.isOpen && s.sendPeer(this.snapshot.hostDeviceCode, "session.hangup", {
        sessionId: this.sessionId,
        reason: t
      });
    } catch {
    }
    try {
      if (r && o) {
        const c = await r.encrypt(nt.Disconnect, new Uint8Array(0));
        await o.send(c);
      }
    } catch {
    }
    try {
      s?.sendDisconnect();
    } catch {
    }
    this.sessionId && this.sessionToken && await this.closeWebSession(), this.resetRuntime(), i === this.generation && this.update({
      phase: "disconnected",
      detail: t,
      signalingConnected: !1,
      failureReason: void 0
    });
  }
  /** Sends one ND-HS/2 encrypted frame over the active transport. */
  async sendEncrypted(t, n) {
    const i = this.channel, s = this.activeTransport;
    if (!i || !s)
      throw new Error("会话尚未连接。");
    const r = await i.encrypt(t, n);
    return await s.send(r), this.update({
      framesSent: this.snapshot.framesSent + 1,
      bytesSent: this.snapshot.bytesSent + r.length
    }), r.length;
  }
  /** Waits until the session reaches one of the requested phases. */
  waitForPhase(t, n = 15e3) {
    return t.includes(this.snapshot.phase) ? Promise.resolve(this.getState()) : new Promise((i, s) => {
      const r = setTimeout(() => {
        o(), s(new Error(`等待会话状态超时（当前：${this.snapshot.phase}）。`));
      }, n), o = this.subscribe((c) => {
        t.includes(c.phase) && (clearTimeout(r), o(), i(c));
      });
    });
  }
  update(t) {
    this.snapshot = { ...this.snapshot, ...t };
    const n = this.getState();
    for (const i of [...this.listeners])
      try {
        i(n);
      } catch {
      }
  }
  async createWebSession(t, n, i) {
    return this.requestJson("/api/v1/web/sessions", {
      method: "POST",
      headers: { "X-NyanDesk-Web": "1" },
      body: {
        hostDeviceCode: n,
        permission: i,
        controllerPublicKey: t.publicKeyBase64Url
      }
    });
  }
  async issueSignalToken(t) {
    return (await this.requestJson("/api/v1/web/signal-token", {
      method: "POST",
      headers: { "X-NyanDesk-Web": "1" },
      body: { publicKey: t.publicKeyBase64Url }
    })).token;
  }
  async openSignal(t, n, i) {
    const s = new Di({
      webSocketFactory: (a) => this.createWebSocket(a),
      onPeer: (a) => this.handlePeer(t, a),
      onError: (a) => this.handleSignalError(t, a),
      onClose: (a) => this.handleSignalClose(t, a),
      onLog: (a, l) => this.options.onLog?.(a, l)
    });
    this.signal = s;
    const r = this.buildWsUrl(
      `/signal?token=${encodeURIComponent(n)}`
    );
    await s.connect(r, this.options.signalTimeoutMs ?? 1e4);
    const o = await s.handshake(
      i.deviceCode,
      "controller",
      i.publicKeyBase64,
      this.options.signalTimeoutMs ?? 1e4
    );
    if (t !== this.generation)
      return;
    this.update({ signalingConnected: !0, detail: `信令已连接（${o.serverVersion}）` });
    const c = await s.ping(this.options.pingTimeoutMs ?? 5e3);
    t === this.generation && this.update({ rttMs: c, signalingConnected: !0, detail: "信令已连接" });
  }
  startPingLoop(t) {
    this.pingTimer && clearInterval(this.pingTimer);
    const n = this.options.pingIntervalMs ?? 15e3;
    this.pingTimer = setInterval(() => {
      const i = this.signal;
      i?.isOpen && i.ping(this.options.pingTimeoutMs ?? 5e3).then((s) => {
        t === this.generation && this.update({ rttMs: s });
      }).catch(() => {
        t === this.generation && this.snapshot.phase !== "connected" && this.failWith("信令心跳超时。");
      });
    }, n);
  }
  async createDirectAttempt(t) {
    try {
      return await ke.create({
        peerConnectionFactory: this.options.peerConnectionFactory,
        gatherTimeoutMs: this.options.iceGatherTimeoutMs ?? 1200,
        onCandidate: (i) => {
          if (!(t !== this.generation || !this.signal?.isOpen))
            try {
              this.sendPeer("session.candidate", {
                sessionId: this.sessionId,
                candidate: i
              });
            } catch {
            }
        },
        onLog: (i, s) => this.options.onLog?.(i, s)
      });
    } catch (n) {
      return this.options.onLog?.(
        "warn",
        `WebRTC 直连初始化失败：${dt(n)}`
      ), null;
    }
  }
  sendPeer(t, n) {
    const i = this.signal;
    if (!i?.isOpen)
      throw new p(1004, "信令连接未打开。");
    i.sendPeer(this.snapshot.hostDeviceCode, t, n, this.sessionId);
  }
  handlePeer(t, n) {
    if (t !== this.generation || this.closing || n.fromDeviceCode && n.fromDeviceCode !== this.snapshot.hostDeviceCode)
      return;
    const i = Ki(n.body);
    switch (n.kind) {
      case "session.accept":
      case "session.answer": {
        const s = un(i.hostPublicKey ?? i.publicKey);
        if (s) {
          if (this.expectedPeerKey && !Xt(this.expectedPeerKey, s)) {
            this.failWith("对方身份公钥不匹配。");
            return;
          }
          this.expectedPeerKey || (this.expectedPeerKey = s);
        }
        this.handleAccepted(t, Ni(i));
        break;
      }
      case "session.reject": {
        const s = typeof i.reason == "string" && i.reason ? `：${i.reason}` : "";
        this.failWith(`对方已拒绝${s}`);
        break;
      }
      case "session.hangup": {
        const s = typeof i.reason == "string" && i.reason ? `（${i.reason}）` : "";
        this.remoteHangup(`对方已挂断${s}`);
        break;
      }
      case "session.candidate": {
        const s = $i(i.candidate ?? i);
        s && this.direct && this.direct.addRemoteCandidate(s).catch(() => {
        });
        break;
      }
    }
  }
  async handleAccepted(t, n) {
    if (!(t !== this.generation || this.closing) && !(this.snapshot.phase !== "waiting" && this.snapshot.phase !== "connecting")) {
      if (this.waitTimer && (clearTimeout(this.waitTimer), this.waitTimer = null), this.snapshot.phase === "waiting" && this.update({ phase: "connecting", detail: "连接中（直连优先）" }), n) {
        this.answerApplied = !0, this.answerGraceTimer && (clearTimeout(this.answerGraceTimer), this.answerGraceTimer = null);
        const i = this.direct;
        if (!i) {
          this.fallbackToRelay(t);
          return;
        }
        try {
          if (await i.applyAnswer(n), t !== this.generation)
            return;
          const s = await i.waitOpen(this.options.directTimeoutMs ?? 5e3);
          if (t !== this.generation)
            return;
          await this.establish(t, s, "direct", i);
        } catch (s) {
          if (t !== this.generation)
            return;
          this.options.onLog?.("warn", `WebRTC 直连失败：${dt(s)}`), i.close(), this.direct = null, this.fallbackToRelay(t);
        }
        return;
      }
      if (!this.direct) {
        this.fallbackToRelay(t);
        return;
      }
      this.answerGraceTimer && clearTimeout(this.answerGraceTimer), this.answerGraceTimer = setTimeout(() => {
        t !== this.generation || this.answerApplied || this.snapshot.phase === "connecting" && (this.direct?.close(), this.direct = null, this.fallbackToRelay(t));
      }, this.options.answerGraceMs ?? 500);
    }
  }
  async fallbackToRelay(t) {
    if (!(t !== this.generation || this.closing || this.relayStarting) && !(this.snapshot.phase === "connected" || this.snapshot.phase === "failed" || this.snapshot.phase === "disconnected")) {
      this.relayStarting = !0, this.answerGraceTimer && (clearTimeout(this.answerGraceTimer), this.answerGraceTimer = null), this.direct?.close(), this.direct = null, this.update({ detail: "直连不可用，切换零知识中继" });
      try {
        const n = await this.requestJson(
          `/api/v1/relay/token?sessionId=${encodeURIComponent(this.sessionId)}`,
          {
            method: "POST",
            authorization: this.sessionToken
          }
        );
        if (t !== this.generation)
          return;
        const i = this.buildRelayUrl(n.relayUrl ?? null, n.token), s = await _e.connect(
          i,
          (r) => this.createWebSocket(r),
          "websocket/relay",
          this.options.signalTimeoutMs ?? 1e4
        );
        if (t !== this.generation) {
          await s.close();
          return;
        }
        this.relayTransport = s, this.update({ mode: "relay", detail: "连接中（零知识中继）" }), await this.establish(t, s, "relay");
      } catch (n) {
        t === this.generation && this.failWith(`中继连接失败：${dt(n)}`);
      }
    }
  }
  async establish(t, n, i, s) {
    this.activeTransport = n;
    try {
      const { channel: r, sas: o } = await this.runHandshake(t, n, i === "relay");
      if (t !== this.generation) {
        r.dispose();
        return;
      }
      this.channel = r, this.pollTimer && (clearInterval(this.pollTimer), this.pollTimer = null), this.waitTimer && (clearTimeout(this.waitTimer), this.waitTimer = null), this.answerGraceTimer && (clearTimeout(this.answerGraceTimer), this.answerGraceTimer = null), this.update({
        phase: "connected",
        mode: i,
        sas: o,
        detail: i === "direct" ? "已连接（P2P 直连）" : "已连接（零知识中继）",
        failureReason: void 0
      }), this.startKeepalive(t), this.receiveLoop(t, n, r);
    } catch (r) {
      if (t !== this.generation)
        return;
      if (i === "direct") {
        s?.close(), this.direct = null, await n.close(), this.activeTransport = null, this.options.onLog?.("warn", `直连握手失败：${dt(r)}`), this.relayStarting = !1, await this.fallbackToRelay(t);
        return;
      }
      this.failWith(`端到端握手失败：${dt(r)}`);
    }
  }
  async runHandshake(t, n, i) {
    const s = this.identity;
    if (!s)
      throw new p(1012, "缺少会话身份。");
    const r = te.createInitiator(s), o = r.start();
    await n.send(o);
    let c = !1;
    i && (this.handshakeRetryTimer = setInterval(() => {
      c || t !== this.generation || n.send(o).catch(() => {
      });
    }, this.options.relayRetryIntervalMs ?? 600));
    const a = this.options.handshakeTimeoutMs ?? 15e3;
    let l = null;
    const h = new Promise((y, B) => {
      l = setTimeout(() => {
        B(new p(1013, "端到端握手超时。"));
      }, a);
    });
    try {
      for (; !r.complete; ) {
        const y = await Promise.race([n.receive(), h]);
        if (t !== this.generation)
          throw new p(1004, "会话已结束。");
        if (!y)
          throw new p(1004, "数据通道已关闭。");
        c = !0, this.handshakeRetryTimer && (clearInterval(this.handshakeRetryTimer), this.handshakeRetryTimer = null);
        const B = r.accept(y);
        for (const R of B.outbound)
          await n.send(R);
        if (B.completed)
          break;
      }
    } finally {
      l && clearTimeout(l), this.handshakeRetryTimer && (clearInterval(this.handshakeRetryTimer), this.handshakeRetryTimer = null);
    }
    if (this.expectedPeerKey && r.peerPublicKey && !Xt(this.expectedPeerKey, r.peerPublicKey))
      throw new p(1012, "对端身份公钥不匹配。");
    const u = r.takeChannel(), d = r.sasCode;
    if (!d)
      throw new p(1012, "握手未产生 SAS。");
    return { channel: u, sas: d };
  }
  startKeepalive(t) {
    this.keepaliveTimer && clearInterval(this.keepaliveTimer);
    const n = this.options.keepaliveIntervalMs ?? 15e3;
    n <= 0 || (this.keepaliveTimer = setInterval(() => {
      if (t !== this.generation || this.snapshot.phase !== "connected")
        return;
      const i = ot(JSON.stringify({ kind: "web.keepalive", at: (/* @__PURE__ */ new Date()).toISOString() }));
      this.sendEncrypted(nt.Stats, i).catch(() => {
      });
    }, n));
  }
  async receiveLoop(t, n, i) {
    for (; t === this.generation && !this.closing; ) {
      const s = await n.receive();
      if (t !== this.generation || this.closing)
        return;
      if (!s) {
        this.remoteHangup("连接已断开。");
        return;
      }
      let r;
      try {
        r = await i.decrypt(s);
      } catch (o) {
        this.failWith(`密文校验失败：${dt(o)}`);
        return;
      }
      if (t !== this.generation)
        return;
      if (this.update({
        framesReceived: this.snapshot.framesReceived + 1,
        bytesReceived: this.snapshot.bytesReceived + s.length
      }), r.type === nt.Disconnect) {
        this.remoteHangup("对方已断开。");
        return;
      }
      r.type === nt.Ping && this.sendEncrypted(nt.Pong, r.payload).catch(() => {
      }), this.options.onFrame?.(r);
    }
  }
  startPolling(t) {
    this.pollTimer && clearInterval(this.pollTimer), this.pollTimer = setInterval(() => {
      this.pollSession(t);
    }, this.options.pollIntervalMs ?? 1e3);
  }
  async pollSession(t) {
    if (!(t !== this.generation || !this.sessionId || !this.sessionToken) && !(this.snapshot.phase !== "waiting" && this.snapshot.phase !== "connecting"))
      try {
        const n = await this.requestJson(
          `/api/v1/sessions/${encodeURIComponent(this.sessionId)}`,
          { method: "GET", authorization: this.sessionToken }
        );
        if (t !== this.generation)
          return;
        n.state === 1 || n.state === 2 ? this.snapshot.phase === "waiting" && this.handleAccepted(t, null) : n.state === 3 ? this.failWith("对方已拒绝。") : n.state === 4 ? this.remoteHangup("会话已关闭。") : n.state === 5 && this.failWith("会话已过期。");
      } catch (n) {
        n instanceof ue && (n.status === 401 || n.status === 404) && this.failWith("会话已失效。");
      }
  }
  handleSignalError(t, n) {
    if (!(t !== this.generation || this.closing)) {
      if (this.snapshot.phase === "connected") {
        this.options.onLog?.("warn", `信令错误：${n.message}`);
        return;
      }
      if (n.code === 1004) {
        this.failWith("目标设备离线。");
        return;
      }
      if (n.code === 1005) {
        this.failWith("信令路由被拒绝。");
        return;
      }
      if (n.code === 1012) {
        this.failWith("信令认证失败。");
        return;
      }
      this.failWith(`信令错误：${n.message}`);
    }
  }
  handleSignalClose(t, n) {
    if (!(t !== this.generation || this.closing)) {
      if (this.snapshot.phase === "connected") {
        this.update({ signalingConnected: !1 }), this.options.onLog?.("warn", n);
        return;
      }
      he.includes(this.snapshot.phase) && this.failWith(n);
    }
  }
  remoteHangup(t) {
    this.closing || (this.closing = !0, this.generation++, this.closeSessionQuietly(), this.resetRuntime(), this.update({
      phase: "disconnected",
      detail: t,
      signalingConnected: !1,
      failureReason: void 0
    }), this.closing = !1);
  }
  failWith(t) {
    this.closing || (this.closing = !0, this.generation++, this.closeSessionQuietly(), this.resetRuntime(), this.update({
      phase: "failed",
      detail: t,
      failureReason: t,
      signalingConnected: !1
    }), this.closing = !1);
  }
  closeSessionQuietly() {
    const t = this.sessionId, n = this.sessionToken;
    !t || !n || this.requestJson(
      `/api/v1/sessions/${encodeURIComponent(t)}/close`,
      { method: "POST", authorization: n }
    ).catch(() => {
    });
  }
  resetRuntime() {
    for (const n of [this.pingTimer, this.pollTimer, this.keepaliveTimer, this.handshakeRetryTimer])
      n && clearInterval(n);
    for (const n of [this.waitTimer, this.answerGraceTimer])
      n && clearTimeout(n);
    this.pingTimer = null, this.pollTimer = null, this.keepaliveTimer = null, this.handshakeRetryTimer = null, this.waitTimer = null, this.answerGraceTimer = null, this.direct?.close(), this.direct = null;
    const t = [this.activeTransport, this.relayTransport];
    this.activeTransport = null, this.relayTransport = null;
    for (const n of t)
      n && n.close();
    this.channel?.dispose(), this.channel = null, this.signal?.close(), this.signal = null, this.relayStarting = !1, this.answerApplied = !1, this.expectedPeerKey = null, this.identity && (this.identity.seed.fill(0), this.identity = null), this.sessionId = "", this.sessionToken = "", this.controllerDeviceCode = "";
  }
  async closeWebSession() {
    try {
      await this.requestJson(
        `/api/v1/sessions/${encodeURIComponent(this.sessionId)}/close`,
        { method: "POST", authorization: this.sessionToken }
      );
    } catch {
    }
  }
  async requestJson(t, n) {
    const i = this.options.fetchImpl ?? (typeof fetch < "u" ? fetch : null);
    if (!i)
      throw new Error("当前环境缺少 fetch。");
    const s = {
      Accept: "application/json",
      ...n.headers ?? {}
    };
    n.body !== void 0 && (s["Content-Type"] = "application/json"), n.authorization && (s.Authorization = `Bearer ${n.authorization}`);
    const r = await i(this.buildHttpUrl(t), {
      method: n.method,
      credentials: "same-origin",
      cache: "no-store",
      redirect: "error",
      headers: s,
      ...n.body === void 0 ? {} : { body: JSON.stringify(n.body) }
    }), o = await r.text();
    let c = null;
    if (o)
      try {
        c = JSON.parse(o);
      } catch {
        c = null;
      }
    if (!r.ok) {
      const a = c?.error;
      throw new ue(
        r.status,
        a?.code ?? `http_${r.status}`,
        a?.message ?? `请求失败（HTTP ${r.status}）。`
      );
    }
    return c;
  }
  resolveOrigin() {
    const t = this.options.origin?.trim();
    if (t)
      return t.replace(/\/+$/u, "");
    if (typeof location < "u" && location.origin)
      return location.origin;
    throw new Error("缺少服务器地址。");
  }
  buildHttpUrl(t) {
    return /^https?:\/\//u.test(t) ? t : `${this.resolveOrigin()}${t.startsWith("/") ? t : `/${t}`}`;
  }
  buildWsUrl(t) {
    if (/^wss?:\/\//u.test(t))
      return this.assertSecureWebSocket(t), t;
    const n = new URL(this.resolveOrigin());
    this.applySecureWsProtocol(n);
    const i = new URL(t, n);
    return i.protocol = n.protocol, i.toString();
  }
  buildRelayUrl(t, n) {
    if (!t)
      return this.buildWsUrl(`/relay?token=${encodeURIComponent(n)}`);
    const i = new URL(t, this.resolveOrigin());
    if (i.protocol === "https:")
      i.protocol = "wss:";
    else if (i.protocol === "http:") {
      if (!fe(i.hostname))
        throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
      i.protocol = "ws:";
    } else
      this.assertSecureWebSocket(i.toString());
    return i.searchParams.set("token", n), i.toString();
  }
  applySecureWsProtocol(t) {
    if (t.protocol === "https:") {
      t.protocol = "wss:";
      return;
    }
    if (t.protocol === "http:") {
      if (!fe(t.hostname))
        throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
      t.protocol = "ws:";
      return;
    }
    throw new Error("浏览器端必须使用 HTTPS + WSS 加密连接。");
  }
  assertSecureWebSocket(t) {
    const n = new URL(t);
    if (n.protocol === "ws:" && !fe(n.hostname))
      throw new Error("浏览器端必须使用 WSS 加密 WebSocket。");
    if (n.protocol !== "ws:" && n.protocol !== "wss:")
      throw new Error("WebSocket 地址无效。");
  }
  createWebSocket(t) {
    if (this.options.webSocketFactory)
      return this.options.webSocketFactory(t);
    if (typeof WebSocket > "u")
      throw new Error("当前环境不支持 WebSocket。");
    return new WebSocket(t);
  }
}
function fe(e) {
  const t = e.toLowerCase();
  return t === "localhost" || t === "127.0.0.1" || t === "::1" || t === "[::1]";
}
function dt(e) {
  return e instanceof Error ? e.message : "发生未知错误。";
}
function Ki(e) {
  if (typeof e == "string")
    try {
      const t = JSON.parse(e);
      return t && typeof t == "object" ? t : {};
    } catch {
      return {};
    }
  return e && typeof e == "object" ? e : {};
}
function Ni(e) {
  const t = e.answer ?? e.sdp ?? null;
  if (!t)
    return null;
  if (typeof t == "string")
    return { type: "answer", sdp: t };
  if (typeof t == "object") {
    const n = t;
    if (typeof n.sdp == "string" && n.sdp.length > 0)
      return {
        type: typeof n.type == "string" ? n.type : "answer",
        sdp: n.sdp
      };
  }
  return null;
}
function $i(e) {
  if (!e)
    return null;
  if (typeof e == "string")
    return { candidate: e };
  if (typeof e == "object") {
    const t = e;
    if (typeof t.candidate == "string" && t.candidate.length > 0)
      return {
        candidate: t.candidate,
        sdpMid: typeof t.sdpMid == "string" ? t.sdpMid : null,
        sdpMLineIndex: typeof t.sdpMLineIndex == "number" ? t.sdpMLineIndex : null
      };
  }
  return null;
}
function un(e) {
  if (typeof e != "string" || e.length === 0)
    return null;
  try {
    const t = e.length === 43 ? is(e) : dn(e);
    return t.length === 32 ? t : null;
  } catch {
    return null;
  }
}
const qi = 1, ji = "browser", pt = Object.freeze({
  localExecution: !0,
  dataPlane: "webrtc",
  directFirst: !0,
  relayFallback: !0,
  zeroKnowledgeRelay: !0,
  signaling: "/signal",
  e2ee: "nd-hs/2"
});
function zi() {
  return Object.freeze({
    apiVersion: qi,
    runtime: ji,
    localExecution: pt.localExecution,
    dataPlane: pt.dataPlane,
    directFirst: pt.directFirst,
    relayFallback: pt.relayFallback,
    zeroKnowledgeRelay: pt.zeroKnowledgeRelay,
    signaling: pt.signaling,
    e2ee: pt.e2ee
  });
}
function Wi(e = {}) {
  return new Hi(e);
}
export {
  qi as apiVersion,
  pt as capabilities,
  Wi as createSessionRuntime,
  zi as describeKernel,
  ji as runtime
};

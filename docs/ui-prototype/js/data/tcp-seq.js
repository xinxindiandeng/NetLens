/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.22）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* TCP 序列表模拟（v3.22，纯函数，不读写 state）：
 *  - 按「端点对」归并一条流：客户端 IP ↔ 服务端 IP:端口（服务端取两端口较小者；忽略客户端临时源端口，
 *    因为演示数据的源端口逐包变化；正式实现按协议树的真实 4 元组流分组）
 *  - 相对序号：每个方向首包为 0，按载荷字节推进；相对确认号 = 反方向已连续收到的字节数
 *  - 确定性事件：同一条流 + 同一位置 + 同一包序号 → 永远得到同一结果（页面刷新 / 追加新包不改变前面的行）
 *    roll < 7 → 重传（复用上一段的起始序号与长度，不推进发送窗口）
 *    7 ≤ roll < 14 → 乱序（跳过一段字节，留在途段等待缺口补齐）
 *    存在缺口时 → 补缺口（从连续游标交付；连上缓冲里的乱序段就一并前移）
 *    roll ≥ 96 → 零窗口（窗口 = 0）；零窗口后的下一包 → 窗口更新
 *  - 正式实现：序列号 / 窗口 / 标志来自协议树解析结果（§23 协议树、工具箱「序列号分析」），
 *    重传与乱序由 TCP 重组器判定，不是这里的哈希规则（见 prototype-vs-src.md MOCK-11）。 */
const TCP_SEQ_HDR_BYTES = 54;            /* Ethernet 14 + IPv4 20 + TCP 20 */
const TCP_SEQ_WIN_STD = 64240;
const TCP_SEQ_WIN_UPD = 65535;

function tcpSeqCapable(pkt){
  if (!pkt) return false;
  const stack = String(pkt.stack || '');
  if (/\bTCP\b/.test(stack)) return true;              /* TCP → TLS / HTTP/2 / WS / SSH 等 */
  return /^(HTTP(\/|\b)|TLS\b|SSH\b|WebSocket\b|WS\b)/.test(String(pkt.proto || ''));
}

function tcpSeqPayload(pkt){
  if (!pkt) return 0;
  return Math.max(0, (Number(pkt.len) || 0) - TCP_SEQ_HDR_BYTES);
}

/* 端点拆解：host:port（域名与 IPv4 都取最后一个冒号；无端口时 port = 0） */
function tcpSeqEndpoint(str){
  const s = String(str || '');
  const i = s.lastIndexOf(':');
  if (i <= 0) return { host:s, port:0, raw:s };
  const port = Number(s.slice(i + 1));
  if (!isFinite(port)) return { host:s, port:0, raw:s };
  return { host:s.slice(0, i), port:port, raw:s };
}

/* 流信息：key 与方向（out = 客户端 → 服务端，in = 服务端 → 客户端） */
function tcpFlowInfo(pkt){
  const a = tcpSeqEndpoint(pkt.src), b = tcpSeqEndpoint(pkt.dst);
  let server, client;
  if (a.port && b.port && a.port !== b.port){
    if (a.port < b.port){ server = a; client = b; } else { server = b; client = a; }
  } else if (b.port && !a.port){ server = b; client = a; }
  else if (a.port && !b.port){ server = a; client = b; }
  else if (a.host <= b.host){ server = a; client = b; }
  else { server = b; client = a; }
  const serverStr = server.host + ':' + server.port;
  return { key: client.host + ' ↔ ' + serverStr, server: serverStr, dir: String(pkt.src) === serverStr ? 'in' : 'out' };
}
function tcpFlowKey(pkt){ return tcpFlowInfo(pkt).key; }
function tcpFlowPackets(pkts, key){
  return (pkts || []).filter(p => tcpSeqCapable(p) && tcpFlowKey(p) === key);
}

/* FNV-1a 32 位字符串哈希：只用整数位运算，结果跨浏览器一致 */
function tcpSeqHash(str){
  let h = 2166136261;
  for (let i = 0; i < str.length; i++){
    h ^= str.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}

const TCP_SEQ_MARK_LABEL = { retrans:'重传', ooo:'乱序', fill:'补缺口', zero:'零窗口', winupd:'窗口更新', late:'迟到' };

/* 核心：按采集顺序（= 列表顺序）遍历一条流的 TCP 包，返回序列表行
 * 行：{ index, pkt, dir, relSeq, relAck, payload, win, flags, marks:[{k,t}], markText, markKey } */
function tcpSeqRows(flowPackets, key){
  const st = {
    out: { next:0, expect:0, last:null, zero:false, segs:[] },   /* last = 最近带载荷段 { seq, len }；segs = 已到达但前面有缺口的乱序段 */
    in:  { next:0, expect:0, last:null, zero:false, segs:[] }
  };
  const rows = [];
  (flowPackets || []).forEach((pkt, i) => {
    if (!tcpSeqCapable(pkt)) return;
    const dir = tcpFlowInfo(pkt).dir;
    const d = st[dir], r = dir === 'out' ? st.in : st.out;
    const adv = tcpSeqPayload(pkt);
    const h = tcpSeqHash(key + '|' + dir + '|' + i + '|' + (pkt.seq || 0));
    const roll = h % 100;
    const marks = [];
    let relSeq, sent = adv, delivered = adv;
    if (roll < 7 && d.last && d.last.len > 0){
      /* 重传：重发上一段（起始序号与长度都复用上一段），不推进发送窗口 */
      relSeq = d.last.seq;
      sent = d.last.len;
      delivered = 0;
      marks.push({ k:'retrans', t:TCP_SEQ_MARK_LABEL.retrans });
    } else if (roll >= 7 && roll < 14){
      /* 乱序：跳过 64–256 字节（按哈希取值），留在途段等待前面缺口补齐 */
      const jump = 64 + (h % 5) * 48;
      relSeq = d.next + jump;
      marks.push({ k:'ooo', t:TCP_SEQ_MARK_LABEL.ooo });
      d.next = relSeq + adv;
      d.segs.push({ start:relSeq, end:d.next });
    } else if (d.expect < d.next){
      /* 补缺口：从连续游标交付；交付后连上已在缓冲里的乱序段就一并前移 */
      relSeq = d.expect;
      let ne = Math.min(d.next, d.expect + Math.max(adv, 1));
      d.segs.sort((a, b) => a.start - b.start);
      let merged = true;
      while (merged){
        merged = false;
        for (let si = 0; si < d.segs.length; si++){
          if (d.segs[si].start <= ne){
            ne = Math.max(ne, d.segs[si].end);
            d.segs.splice(si, 1);
            merged = true;
            break;
          }
        }
      }
      d.expect = Math.min(d.next, ne);
      delivered = d.expect - relSeq;
      marks.push({ k:'fill', t:TCP_SEQ_MARK_LABEL.fill });
    } else {
      relSeq = d.next;
      d.next += adv;
      d.expect = d.next;
    }
    /* 记录最近一段带载荷的字节范围（重传按它复用；补缺口按实际交付长度截断） */
    if (marks.every(m => m.k !== 'retrans') && adv > 0){
      d.last = { seq:relSeq, len:Math.max(1, Math.min(sent, delivered)) };
    }
    /* 窗口：零窗口 → 下一包窗口更新 → 其余为常规通告窗口（按哈希在 56048–64240 间变化） */
    let win;
    if (roll >= 96){
      d.zero = true;
      marks.push({ k:'zero', t:TCP_SEQ_MARK_LABEL.zero });
      win = 0;
    } else if (d.zero){
      d.zero = false;
      marks.push({ k:'winupd', t:TCP_SEQ_MARK_LABEL.winupd });
      win = TCP_SEQ_WIN_UPD;
    } else {
      win = TCP_SEQ_WIN_STD - (h % 8192);
    }
    if (pkt.late) marks.push({ k:'late', t:TCP_SEQ_MARK_LABEL.late });
    const relAck = r.expect;
    rows.push({
      index: rows.length + 1,
      pkt: pkt,
      dir: dir,
      relSeq: relSeq,
      relAck: relAck,
      payload: sent,
      win: win,
      flags: sent > 0 ? 'PSH,ACK' : 'ACK',
      marks: marks,
      markText: marks.length ? marks.map(m => m.t).join('·') : '正常',
      markKey: marks.length ? marks[0].k : 'ok'
    });
  });
  return rows;
}

/* 汇总：重传 / 乱序 / 补缺口 / 零窗口 / 窗口更新 / 迟到 各计数（一行可多标记） */
function tcpSeqSummary(rows){
  const s = { total:(rows || []).length, normal:0, retrans:0, ooo:0, fill:0, zero:0, winupd:0, late:0 };
  (rows || []).forEach(row => {
    if (!row.marks.length) s.normal++;
    row.marks.forEach(m => { if (s[m.k] != null) s[m.k]++; });
  });
  return s;
}

/* ────────────────────────────────────────────────────────────────
 * [原型模拟层 · 非规范] docs/ui-prototype（UI 演示层 · v3.21）
 * 本文件是浏览器演示代码（mock 数据 / 全局 state / 模拟抓包 / localStorage / toast / 全量重渲染），
 * 不是客户端实现依据；实现客户端 UI 请先读 docs/ui-spec/README.md（页面 / 面板 / 动作 / 字段契约 + 反误判）。
 * ──────────────────────────────────────────────────────────────── */
/* v3.9 微信与小程序工作台（UI 规范 §32）：演示数据 + 纯函数
 * 纯函数：不读 state、不改入参；页面渲染（js/pages/wechat.js）与 tests/wechat.check.js 共用同一份实现。
 * 注意：本页是一个独立页面（四页签），不是第四条抓包通道（PAGE_CHANNEL 仍只有 nic/app/web）。 */

const WX_TABS = [['flow', '流量'], ['packages', '小程序包'], ['source', '源码'], ['links', '关联']];
const WX_TAB_NAME = { flow: '流量', packages: '小程序包', source: '源码', links: '关联' };
const WX_KINDS = ['all', 'MMTLS', '小程序', 'TLS', '未知'];
const WX_DECODE_VIEWS = [['text', '文本'], ['protobuf', 'Protobuf 树'], ['xml', 'XML'], ['hex', 'Hex']];

/* 环境条数据：版本 / 进程角色 / 能力徽标（§32.2） */
const WX_ENV = {
  version: '4.0.3.21',
  roles: [
    { id: 'main', label: '主进程', on: true },
    { id: 'render', label: '小程序渲染', on: true },
    { id: 'host', label: '应用宿主', on: true },
    { id: 'helper', label: '辅助进程', on: false }
  ],
  caps: [
    { label: '应用抓包', ok: true },
    { label: 'TLS 解密', ok: true },
    { label: 'MMTLS 仅元数据', ok: true, neutral: true }
  ],
  probeMs: 186
};
/* 预设抓包（§32.3：复用应用通道定向抓包，不新增通道） */
const WX_PRESETS = [
  ['miniprogram', '抓取小程序', '仅定向到小程序渲染进程（miniprogram）'],
  ['main', '抓取主进程', '仅定向到微信主进程（main）'],
  ['all-children', '全部子进程', '主进程 + 所有子进程（all-children）']
];

/* 小程序包（§32.2 包列表）：status = discovered | unpacking | unpacked | failed */
const WX_PACKAGES = [
  { id: 'p1', name: '喜茶点单', appid: 'wx7f3a9c2e1b4d6a80', version: '2.14.0', format: 'wxapkg', source: '本机发现', size: 1843200, artifactBytes: 3145728, cacheBytes: 2097152, status: 'unpacked', time: '21:06:12', files: 10, profile: 'default' },
  { id: 'p2', name: '喜茶点单', appid: 'wx7f3a9c2e1b4d6a80', version: '2.15.0', format: 'V1MMWX', source: '导入文件', size: 2097152, artifactBytes: 3407872, cacheBytes: 1572864, status: 'unpacked', time: '21:07:40', files: 11, profile: 'default' },
  { id: 'p3', name: '瑞幸咖啡', appid: null, version: '3.2.1', format: 'V1MMWX', source: '导入目录', size: 2355200, artifactBytes: 0, cacheBytes: 0, status: 'discovered', time: '21:08:02', files: 0, profile: 'default', needAppId: true },
  { id: 'p4', name: '旧版商城', appid: 'wx1a2b3c4d5e6f7081', version: '0.9.4', format: 'wxapkg', source: '导入文件', size: 20480, artifactBytes: 0, cacheBytes: 0, status: 'failed', time: '21:08:30', files: 0, profile: 'default', error: 'WX-3004', errorText: '包内含不安全路径，已中止解包' },
  { id: 'p5', name: '手动画像样本', appid: 'wx55aa66bb77cc88dd', version: '1.2.0', format: 'V1MMWX', source: '导入文件', size: 1572864, artifactBytes: 1310720, cacheBytes: 524288, status: 'unpacked', time: '21:09:15', files: 3, profile: 'custom', profileId: 'wechat-4.0.3-variant-b' },
  { id: 'p6', name: 'DevTools 调试包', appid: 'wx0f1e2d3c4b5a6978', version: '0.1.0', format: 'DevTools', source: '本机发现', size: 409600, artifactBytes: 0, cacheBytes: 0, status: 'discovered', time: '21:09:48', files: 0, profile: 'default' },
  { id: 'p7', name: '待解包示例', appid: 'wx2468ace13579bdf0', version: '4.0.1', format: 'wxapkg', source: '导入文件', size: 786432, artifactBytes: 0, cacheBytes: 0, status: 'unpacking', time: '21:10:05', files: 0, profile: 'default', progress: 46, stage: '生成清单' }
];

/* 包状态徽标（文字化，不只靠颜色） */
const WX_STATUS = {
  discovered: { label: '已发现', cls: 'info' },
  unpacking: { label: '解包中', cls: 'warn' },
  unpacked: { label: '已解包', cls: 'ok' },
  failed: { label: '失败', cls: 'bad' }
};

/* 源码页签：解包产物（p1 = 2.14.0，p2 = 2.15.0，p5 = 手动画像样本） */
const WX_FILES = {
  p1: [
    { path: 'app.js', type: 'js', size: 1240, lines: 42, rev: 'a1',
      decoded: 'App({\n  globalData: {\n    apiBase: "https://service.weixin.qq.com",\n    version: "2.14.0"\n  },\n  onLaunch() {\n    wx.login({\n      success: res => { this.globalData.code = res.code; }\n    });\n  }\n})',
      raw: 'App({globalData:{apiBase:"https://service.weixin.qq.com",version:"2.14.0"},onLaunch(){wx.login({success:res=>{this.globalData.code=res.code}})}})' },
    { path: 'app.json', type: 'json', size: 860, lines: 28, rev: 'a2',
      content: '{\n  "pages": [\n    "pages/index/index",\n    "pages/order/order",\n    "pages/cart/cart"\n  ],\n  "window": {\n    "navigationBarTitleText": "喜茶点单"\n  },\n  "subpackages": [\n    { "root": "pages/order", "pages": ["order"] }\n  ]\n}' },
    { path: 'pages/index/index.js', type: 'js', size: 3120, lines: 96, rev: 'a3',
      decoded: 'Page({\n  data: {\n    drinks: [],\n    loading: true\n  },\n  onLoad() {\n    this.loadMenu();\n  },\n  loadMenu() {\n    request.get("/wxapp/menu/list").then(list => {\n      this.setData({ drinks: list, loading: false });\n    });\n  },\n  chooseDrink(e) {\n    wx.navigateTo({ url: "/pages/order/order?id=" + e.currentTarget.dataset.id });\n  }\n})',
      raw: 'Page({data:{drinks:[],loading:true},onLoad(){this.loadMenu()},loadMenu(){request.get("/wxapp/menu/list").then(list=>{this.setData({drinks:list,loading:false})})},chooseDrink(e){wx.navigateTo({url:"/pages/order/order?id="+e.currentTarget.dataset.id})}})' },
    { path: 'pages/index/index.wxml', type: 'wxml', size: 2140, lines: 64, rev: 'a4',
      content: '<view class="page">\n  <view class="banner">喜茶点单</view>\n  <block wx:for="{{drinks}}" wx:key="id">\n    <view class="drink-card" bindtap="chooseDrink" data-id="{{item.id}}">\n      <text class="name">{{item.name}}</text>\n      <text class="price">¥{{item.price}}</text>\n    </view>\n  </block>\n</view>' },
    { path: 'pages/index/index.wxss', type: 'wxss', size: 3980, lines: 180, rev: 'a5',
      content: '.page {\n  padding: 24rpx;\n}\n.banner {\n  height: 240rpx;\n  border-radius: 16rpx;\n}\n.drink-card {\n  display: flex;\n  justify-content: space-between;\n  padding: 20rpx;\n}' },
    { path: 'pages/order/order.js', type: 'js', size: 5460, lines: 168, rev: 'a6',
      decoded: 'Page({\n  data: { order: null, expression: "1 + 2" },\n  submit() {\n    const fn = eval("(" + this.data.expression + ")");\n    request.post("/wxapp/order/submit", { order: this.data.order, total: fn() }).then(() => {\n      wx.showToast({ title: "下单成功" });\n    });\n  }\n})',
      raw: 'Page({data:{order:null,expression:"1 + 2"},submit(){const fn=eval("("+this.data.expression+")");request.post("/wxapp/order/submit",{order:this.data.order,total:fn()}).then(()=>{wx.showToast({title:"下单成功"})})}})' },
    { path: 'pages/order/order.wxml', type: 'wxml', size: 1820, lines: 52, rev: 'a7',
      content: '<view class="order">\n  <view wx:if="{{order}}">\n    <text>订单号：{{order.id}}</text>\n    <button bindtap="submit">提交订单</button>\n  </view>\n</view>' },
    { path: 'utils/request.js', type: 'js', size: 2260, lines: 74, rev: 'a8',
      decoded: 'const debugBase = "http://10.0.2.9:8080";\nconst base = "https://service.weixin.qq.com";\nfunction request(method, url, data) {\n  return new Promise((resolve, reject) => {\n    wx.request({ url: base + url, method, data, success: r => resolve(r.data), fail: reject });\n  });\n}\nmodule.exports = { get: u => request("GET", u), post: (u, d) => request("POST", u, d) };',
      raw: 'const debugBase="http://10.0.2.9:8080";const base="https://service.weixin.qq.com";function request(method,url,data){return new Promise((resolve,reject)=>{wx.request({url:base+url,method,data,success:r=>resolve(r.data),fail:reject})})}module.exports={get:u=>request("GET",u),post:(u,d)=>request("POST",u,d)}' },
    { path: 'assets/logo.png', type: 'bin', size: 18432, lines: 0, rev: 'a9' },
    { path: 'pages/cart/cart.js', type: 'js', size: 2880, lines: 88, rev: 'a10',
      decoded: 'Page({\n  data: { items: [] },\n  onShow() {\n    this.setData({ items: getApp().globalData.cart || [] });\n  },\n  checkout() {\n    wx.navigateTo({ url: "/pages/order/order" });\n  }\n})',
      raw: 'Page({data:{items:[]},onShow(){this.setData({items:getApp().globalData.cart||[]})},checkout(){wx.navigateTo({url:"/pages/order/order"})}})' }
  ],
  p2: [
    { path: 'app.js', type: 'js', size: 1360, lines: 46, rev: 'b1', plus: 6, minus: 2,
      decoded: 'App({\n  globalData: {\n    apiBase: "https://service.weixin.qq.com",\n    version: "2.15.0",\n    theme: "light"\n  },\n  onLaunch() {\n    wx.login({\n      success: res => { this.globalData.code = res.code; }\n    });\n  }\n})',
      raw: 'App({globalData:{apiBase:"https://service.weixin.qq.com",version:"2.15.0",theme:"light"},onLaunch(){wx.login({success:res=>{this.globalData.code=res.code}})}})' },
    { path: 'app.json', type: 'json', size: 860, lines: 28, rev: 'a2',
      content: '{\n  "pages": [\n    "pages/index/index",\n    "pages/order/order",\n    "pages/cart/cart"\n  ],\n  "window": {\n    "navigationBarTitleText": "喜茶点单"\n  },\n  "subpackages": [\n    { "root": "pages/order", "pages": ["order"] }\n  ]\n}' },
    { path: 'pages/index/index.js', type: 'js', size: 3120, lines: 96, rev: 'a3',
      decoded: 'Page({\n  data: {\n    drinks: [],\n    loading: true\n  },\n  onLoad() {\n    this.loadMenu();\n  },\n  loadMenu() {\n    request.get("/wxapp/menu/list").then(list => {\n      this.setData({ drinks: list, loading: false });\n    });\n  },\n  chooseDrink(e) {\n    wx.navigateTo({ url: "/pages/order/order?id=" + e.currentTarget.dataset.id });\n  }\n})',
      raw: 'Page({data:{drinks:[],loading:true},onLoad(){this.loadMenu()},loadMenu(){request.get("/wxapp/menu/list").then(list=>{this.setData({drinks:list,loading:false})})},chooseDrink(e){wx.navigateTo({url:"/pages/order/order?id="+e.currentTarget.dataset.id})}})' },
    { path: 'pages/index/index.wxml', type: 'wxml', size: 2290, lines: 68, rev: 'b4', plus: 5, minus: 1,
      content: '<view class="page">\n  <view class="banner">喜茶点单 · 新品</view>\n  <block wx:for="{{drinks}}" wx:key="id">\n    <view class="drink-card" bindtap="chooseDrink" data-id="{{item.id}}">\n      <text class="name">{{item.name}}</text>\n      <text class="price">¥{{item.price}}</text>\n      <text class="tag" wx:if="{{item.hot}}">热销</text>\n    </view>\n  </block>\n</view>' },
    { path: 'pages/index/index.wxss', type: 'wxss', size: 3980, lines: 180, rev: 'a5',
      content: '.page {\n  padding: 24rpx;\n}\n.banner {\n  height: 240rpx;\n  border-radius: 16rpx;\n}\n.drink-card {\n  display: flex;\n  justify-content: space-between;\n  padding: 20rpx;\n}' },
    { path: 'pages/order/order.js', type: 'js', size: 5680, lines: 172, rev: 'b6', plus: 9, minus: 5,
      decoded: 'Page({\n  data: { order: null, expression: "1 + 2", coupon: null },\n  submit() {\n    const fn = eval("(" + this.data.expression + ")");\n    request.post("/wxapp/order/submit", {\n      order: this.data.order,\n      coupon: this.data.coupon,\n      total: fn()\n    }).then(() => {\n      wx.showToast({ title: "下单成功" });\n    });\n  }\n})',
      raw: 'Page({data:{order:null,expression:"1 + 2",coupon:null},submit(){const fn=eval("("+this.data.expression+")");request.post("/wxapp/order/submit",{order:this.data.order,coupon:this.data.coupon,total:fn()}).then(()=>{wx.showToast({title:"下单成功"})})}})' },
    { path: 'utils/request.js', type: 'js', size: 2260, lines: 74, rev: 'a8',
      decoded: 'const debugBase = "http://10.0.2.9:8080";\nconst base = "https://service.weixin.qq.com";\nfunction request(method, url, data) {\n  return new Promise((resolve, reject) => {\n    wx.request({ url: base + url, method, data, success: r => resolve(r.data), fail: reject });\n  });\n}\nmodule.exports = { get: u => request("GET", u), post: (u, d) => request("POST", u, d) };',
      raw: 'const debugBase="http://10.0.2.9:8080";const base="https://service.weixin.qq.com";function request(method,url,data){return new Promise((resolve,reject)=>{wx.request({url:base+url,method,data,success:r=>resolve(r.data),fail:reject})})}module.exports={get:u=>request("GET",u),post:(u,d)=>request("POST",u,d)}' },
    { path: 'assets/logo.png', type: 'bin', size: 20480, lines: 0, rev: 'b9' },
    { path: 'pages/cart/cart.js', type: 'js', size: 2880, lines: 88, rev: 'a10',
      decoded: 'Page({\n  data: { items: [] },\n  onShow() {\n    this.setData({ items: getApp().globalData.cart || [] });\n  },\n  checkout() {\n    wx.navigateTo({ url: "/pages/order/order" });\n  }\n})',
      raw: 'Page({data:{items:[]},onShow(){this.setData({items:getApp().globalData.cart||[]})},checkout(){wx.navigateTo({url:"/pages/order/order"})}})' },
    { path: 'pages/pay/pay.js', type: 'js', size: 3320, lines: 102, rev: 'b11',
      decoded: 'Page({\n  data: { paid: false },\n  pay() {\n    wx.requestPayment({\n      timeStamp: this.data.ts,\n      nonceStr: this.data.nonce,\n      success: () => this.setData({ paid: true })\n    });\n  }\n})',
      raw: 'Page({data:{paid:false},pay(){wx.requestPayment({timeStamp:this.data.ts,nonceStr:this.data.nonce,success:()=>this.setData({paid:true})})}})' },
    { path: 'pages/pay/pay.wxml', type: 'wxml', size: 1460, lines: 44, rev: 'b12',
      content: '<view class="pay">\n  <text>支付金额：¥{{amount}}</text>\n  <button bindtap="pay">确认支付</button>\n</view>' }
  ],
  p5: [
    { path: 'app.js', type: 'js', size: 980, lines: 32, rev: 'c1',
      decoded: 'App({\n  onLaunch() {\n    // 手动画像样本（wechat-4.0.3-variant-b）\n  }\n})',
      raw: 'App({onLaunch(){}})' },
    { path: 'app.json', type: 'json', size: 420, lines: 14, rev: 'c2',
      content: '{\n  "pages": [\n    "pages/index/index"\n  ]\n}' },
    { path: 'pages/index/index.js', type: 'js', size: 1520, lines: 52, rev: 'c3',
      decoded: 'Page({\n  data: { title: "手动画像样本" },\n  onLoad() {\n    wx.setNavigationBarTitle({ title: this.data.title });\n  }\n})',
      raw: 'Page({data:{title:"手动画像样本"},onLoad(){wx.setNavigationBarTitle({title:this.data.title})}})' }
  ]
};

/* 清单（§32.2 源码页签下方）：页面 / 组件 / 分包 / API / 域名 */
const WX_INVENTORY = {
  p1: {
    pages: ['pages/index/index', 'pages/order/order', 'pages/cart/cart'],
    components: ['components/drink-card', 'components/order-item'],
    subpackages: ['pages/order'],
    apis: ['wx.login', 'wx.request', 'wx.navigateTo', 'wx.showToast'],
    domains: ['service.weixin.qq.com', 'api.weixin.qq.com']
  },
  p2: {
    pages: ['pages/index/index', 'pages/order/order', 'pages/cart/cart', 'pages/pay/pay'],
    components: ['components/drink-card', 'components/order-item'],
    subpackages: ['pages/order', 'pages/pay'],
    apis: ['wx.login', 'wx.request', 'wx.navigateTo', 'wx.requestPayment', 'wx.showToast'],
    domains: ['service.weixin.qq.com', 'api.weixin.qq.com']
  },
  p5: {
    pages: ['pages/index/index'],
    components: [],
    subpackages: [],
    apis: ['wx.setNavigationBarTitle'],
    domains: []
  }
};

/* 风险发现（静态扫描，不执行代码；规则见专项文档 §五：WX-R01…WX-R07） */
const WX_RISKS = {
  p1: [
    { code: 'WX-R03', severity: 'warn', title: '使用 eval / 动态执行代码', file: 'pages/order/order.js', line: 128, snippet: 'const fn = eval("(" + this.data.expression + ")")', advice: '静态提示；确认来源可信，运行时不执行任何脚本' },
    { code: 'WX-R01', severity: 'info', title: '明文 HTTP 域名', file: 'utils/request.js', line: 12, snippet: 'const debugBase = "http://10.0.2.9:8080"', advice: '仅调试地址，发布包应移除' }
  ],
  p2: [
    { code: 'WX-R03', severity: 'warn', title: '使用 eval / 动态执行代码', file: 'pages/order/order.js', line: 132, snippet: 'const fn = eval("(" + this.data.expression + ")")', advice: '静态提示；确认来源可信，运行时不执行任何脚本' },
    { code: 'WX-R05', severity: 'warn', title: 'WebView 加载外部域名', file: 'pages/pay/pay.js', line: 64, snippet: 'webview.loadURL("https://pay.example.com")', advice: '核对域名白名单' }
  ],
  p5: []
};

/* 流量页签（§32.2）：MMTLS 仅元数据、小程序 TLS 解密（需 Key Log）、固定证书未解密、未知 */
const WX_FLOW = [
  { seq: 3101, time: '21:11:02.118', method: 'POST', proto: 'TLS 1.3', host: 'api.weixin.qq.com', path: '/v1/sync', status: 200, size: 642, owner: 'high', kind: 'MMTLS', decrypt: '仅元数据', decryptable: false, reason: 'MMTLS 已加密（协议设计），仅解析密文帧元数据；不破解、不 MITM' },
  { seq: 3102, time: '21:11:02.240', method: 'GET', proto: 'TLS 1.3', host: 'service.weixin.qq.com', path: '/wxapp/order/list', status: 200, size: 1180, owner: 'exact', kind: '小程序', appid: 'wx7f3a9c2e1b4d6a80', version: '2.14.0', decrypt: '已解密', decryptable: true, page: 'pages/order/order', keySource: 'NSS Key Log',
    layers: [['TLS 1.3', 'ok', '1180 → 964 B'], ['HTTP/1.1', 'ok', '964 → 940 B'], ['gzip', 'ok', '940 → 2410 B'], ['JSON', 'ok', '2410 → 2410 B']],
    body: '{\n  "errcode": 0,\n  "data": {\n    "orders": [\n      { "id": "20261219001", "status": "制作中", "amount": 18.00 },\n      { "id": "20261219002", "status": "已完成", "amount": 24.00 }\n    ]\n  }\n}' },
  { seq: 3103, time: '21:11:02.402', method: 'POST', proto: 'TLS 1.3', host: 'service.weixin.qq.com', path: '/wxapp/order/submit', status: 200, size: 786, owner: 'exact', kind: '小程序', appid: 'wx7f3a9c2e1b4d6a80', version: '2.15.0', decrypt: '已解密', decryptable: true, page: 'pages/pay/pay', keySource: 'NSS Key Log',
    layers: [['TLS 1.3', 'ok', '786 → 612 B'], ['HTTP/1.1', 'ok', '612 → 590 B'], ['gzip', 'ok', '590 → 1280 B'], ['JSON', 'ok', '1280 → 1280 B']],
    body: '{\n  "errcode": 0,\n  "data": {\n    "orderId": "20261219003",\n    "paid": true,\n    "amount": 24.00\n  }\n}' },
  { seq: 3104, time: '21:11:02.515', method: 'POST', proto: 'TLS 1.2', host: 'szextshort.weixin.qq.com', path: '/cgi-bin/micromsg-bin/getprofile', status: 0, size: 512, owner: 'high', kind: 'TLS', decrypt: '未解密', decryptable: false, reason: '证书固定 / 握手失败（WX-2002）；不提供绕过入口' },
  { seq: 3105, time: '21:11:02.640', method: 'GET', proto: 'TLS 1.3', host: 'service.weixin.qq.com', path: '/wxapp/cart/count', status: 0, size: 428, owner: 'exact', kind: '小程序', appid: 'wx7f3a9c2e1b4d6a80', version: '2.14.0', decrypt: '未解密', decryptable: false, reason: '未匹配到 TLS 密钥（WX-2001）；可加载 Key Log' },
  { seq: 3106, time: '21:11:02.704', method: '—', proto: 'TLS 1.3', host: '101.91.37.22:443', path: '—', status: 0, size: 312, owner: 'inferred', kind: '未知', decrypt: '未解密', decryptable: false, reason: '非微信协议特征，不尝试解码' },
  { seq: 3107, time: '21:11:02.811', method: 'POST', proto: 'TLS 1.3', host: 'api.weixin.qq.com', path: '/v1/profile', status: 200, size: 598, owner: 'high', kind: 'MMTLS', decrypt: '仅元数据', decryptable: false, reason: 'MMTLS 已加密（协议设计），仅解析密文帧元数据；不破解、不 MITM' },
  /* v3.18：流量扩量（7 → 15 条）：只补 MMTLS / TLS / 未知三类，小程序仍为 3 条，故「关联」分组不变 */
  { seq: 3108, time: '21:11:02.902', method: 'POST', proto: 'TLS 1.3', host: 'api.weixin.qq.com', path: '/v1/heartbeat', status: 200, size: 276, owner: 'high', kind: 'MMTLS', decrypt: '仅元数据', decryptable: false, reason: 'MMTLS 已加密（协议设计），仅解析密文帧元数据；不破解、不 MITM' },
  { seq: 3109, time: '21:11:03.014', method: 'GET', proto: 'TLS 1.3', host: 'long.weixin.qq.com', path: '/cgi-bin/getip', status: 200, size: 184, owner: 'high', kind: 'MMTLS', decrypt: '仅元数据', decryptable: false, reason: 'MMTLS 已加密（协议设计），仅解析密文帧元数据；不破解、不 MITM' },
  { seq: 3110, time: '21:11:03.126', method: 'POST', proto: 'TLS 1.3', host: 'api.weixin.qq.com', path: '/v1/message/sync', status: 200, size: 1024, owner: 'high', kind: 'MMTLS', decrypt: '仅元数据', decryptable: false, reason: 'MMTLS 已加密（协议设计），仅解析密文帧元数据；不破解、不 MITM' },
  { seq: 3111, time: '21:11:03.238', method: 'POST', proto: 'TLS 1.2', host: 'szextshort.weixin.qq.com', path: '/cgi-bin/micromsg-bin/newsync', status: 0, size: 468, owner: 'high', kind: 'TLS', decrypt: '未解密', decryptable: false, reason: '证书固定 / 握手失败（WX-2002）；不提供绕过入口' },
  { seq: 3112, time: '21:11:03.350', method: 'POST', proto: 'TLS 1.2', host: 'szshort.weixin.qq.com', path: '/cgi-bin/micromsg-bin/uploadmsgimg', status: 0, size: 1536, owner: 'high', kind: 'TLS', decrypt: '未解密', decryptable: false, reason: '未匹配到 TLS 密钥（WX-2001）；可加载 Key Log' },
  { seq: 3113, time: '21:11:03.462', method: 'GET', proto: 'TLS 1.3', host: 'res.wx.qq.com', path: '/connect/zh_CN/htmledition/js/a.js', status: 200, size: 96, owner: 'exact', kind: 'TLS', decrypt: '未解密', decryptable: false, reason: '未匹配到 TLS 密钥（WX-2001）；可加载 Key Log' },
  { seq: 3114, time: '21:11:03.574', method: '—', proto: 'TLS 1.3', host: '101.91.37.22:443', path: '—', status: 0, size: 240, owner: 'inferred', kind: '未知', decrypt: '未解密', decryptable: false, reason: '非微信协议特征，不尝试解码' },
  { seq: 3115, time: '21:11:03.686', method: '—', proto: 'QUIC', host: '183.3.226.35:443', path: '—', status: 0, size: 1320, owner: 'unknown', kind: '未知', decrypt: '未解密', decryptable: false, reason: 'UDP 443 未解密（未配置 QUIC 密钥），仅显示元数据' }
];

/* 存储与保留策略（§32.1 / §32.3 v3.12）：默认值对应 wx_settings.retention_v1 */
const WX_RETENTION = { maxPackages: 50, maxAgeDays: 30, maxCacheBytes: 268435456 };
/* 表单写回根（data-field="wx.*"）：由 panel-data.js 的 FIELD_ROOTS 引用 */
const WX_FORM = {
  profile: '{\n  "magic": "V1MMWX",\n  "headerLen": 14,\n  "kdf": "pbkdf2-hmac-sha1",\n  "iterations": 1000,\n  "offset": 14\n}',
  appid: '',
  retMax: WX_RETENTION.maxPackages,
  retDays: WX_RETENTION.maxAgeDays,
  retCacheMB: Math.round(WX_RETENTION.maxCacheBytes / 1048576)
};
if (typeof FIELD_ROOTS !== 'undefined') FIELD_ROOTS.wx = WX_FORM;

/* =========================================================================
 * 纯函数（页面渲染与自检共用）
 * ========================================================================= */

/* 门控：模块未启用 → 占位；未同意授权 → 授权页；否则工作台（§32.1 / §32.9） */
function wxGateState(moduleEnabled, consent){
  if (!moduleEnabled) return 'disabled';
  if (!consent) return 'consent';
  return 'ready';
}

/* V1MMWX 缺 appid 时的行内校验（^wx[0-9a-f]{16}$） */
function wxValidAppId(s){ return /^wx[0-9a-f]{16}$/.test(String(s || '')); }

function wxPkgById(id, list){ return (list || WX_PACKAGES).find(p => p.id === id) || null; }

/* 状态机允许动作（§32.9 表：关键状态与允许/禁止动作） */
const WX_STATUS_ACTIONS = {
  consent: ['agree', 'cancel', 'leave'],
  probing: ['cancel', 'switch-tab'],
  workbench: ['switch-tab', 'capture', 'import', 'discover', 'storage', 'revoke'],
  discovered: ['unpack', 'delete', 'profile'],
  unpacking: ['cancel'],
  unpacked: ['source', 'inventory', 'compare', 'link', 'export', 'delete'],
  failed: ['retry', 'delete'],
  storage: ['delete-package', 'clear-cache', 'save-retention', 'close'],
  empty: ['import', 'discover', 'storage']
};
function wxAllowed(status, action){
  return (WX_STATUS_ACTIONS[status] || []).indexOf(action) >= 0;
}

/* 流量分类过滤 + 行可解密判定（MMTLS 永不显示解密按钮） */
function wxFilterFlow(rows, kind){
  const list = rows || WX_FLOW;
  if (!kind || kind === 'all') return list.slice();
  return list.filter(r => r.kind === kind);
}
function wxRowDecryptable(row){
  return !!(row && row.decryptable && row.kind !== 'MMTLS');
}
function wxFlowCounts(rows){
  const list = rows || WX_FLOW, out = { all: list.length };
  list.forEach(r => { out[r.kind] = (out[r.kind] || 0) + 1; });
  return out;
}

/* 流量 → 小程序关联分组（只统计已解密且有 appid 的请求） */
function wxLinks(flow, packages){
  const rows = flow || WX_FLOW, pkgs = packages || WX_PACKAGES;
  const map = {};
  rows.forEach(r => {
    if (!r.appid) return;
    const pkg = pkgs.find(x => x.appid === r.appid && x.status === 'unpacked');
    const key = r.appid + '@' + (r.version || '—');
    if (!map[key]) map[key] = { pkgId: pkg ? pkg.id : null, appid: r.appid, version: r.version || '—', name: pkg ? pkg.name : '未导入', requests: 0, linked: 0, routes: [] };
    map[key].requests++;
    if (r.decrypt === '已解密'){
      map[key].linked++;
      if (r.page && map[key].routes.indexOf(r.page) < 0) map[key].routes.push(r.page);
    }
  });
  const groups = Object.keys(map).map(k => map[k]);
  const total = rows.filter(r => r.kind === '小程序').length;
  const linked = groups.reduce((n, g) => n + g.linked, 0);
  return { groups, total, linked, unlinked: total - linked };
}

/* 存储用量（§32.2 存储面板）：包体 + 产物 + 解码缓存 */
function wxStorageUsage(list){
  const pkgs = list || WX_PACKAGES;
  const sum = k => pkgs.reduce((n, p) => n + (p[k] || 0), 0);
  const pkgBytes = sum('size'), artifactBytes = sum('artifactBytes'), cacheBytes = sum('cacheBytes');
  return { count: pkgs.length, pkgBytes, artifactBytes, cacheBytes, totalBytes: pkgBytes + artifactBytes + cacheBytes };
}

/* 删除单包（级联清理产物与缓存）：返回被删包；不触碰会话库 */
function wxDeletePackage(id){
  const i = WX_PACKAGES.findIndex(p => p.id === id);
  if (i < 0) return null;
  return WX_PACKAGES.splice(i, 1)[0];
}

/* 保留策略校验与写回（对应 SetMiniProgramRetentionCommand / wx_settings.retention_v1） */
function wxRetentionErrors(r){
  const errs = [];
  if (!r || !Number.isInteger(r.maxPackages) || r.maxPackages < 1) errs.push('最大包数须为 ≥ 1 的整数');
  if (!r || !Number.isInteger(r.maxAgeDays) || r.maxAgeDays < 1) errs.push('最长保留天数须为 ≥ 1 的整数');
  if (!r || !Number.isInteger(r.maxCacheBytes) || r.maxCacheBytes < 1048576) errs.push('缓存上限须为 ≥ 1 MB 的整数');
  return errs;
}
function wxApplyRetention(r){
  const errs = wxRetentionErrors(r);
  if (errs.length) return { ok: false, errors: errs };
  WX_RETENTION.maxPackages = r.maxPackages;
  WX_RETENTION.maxAgeDays = r.maxAgeDays;
  WX_RETENTION.maxCacheBytes = r.maxCacheBytes;
  return { ok: true, errors: [] };
}

/* 手动画像校验（§32.3 / W13）：字段级错误，失败不开始解密 */
function wxValidateProfile(text){
  let obj;
  try { obj = JSON.parse(String(text || '')); } catch (e){ return { ok: false, profile: null, errors: [{ field: 'JSON', msg: '不是合法 JSON：' + e.message }] }; }
  const errs = [];
  if (!obj || typeof obj !== 'object') return { ok: false, profile: null, errors: [{ field: 'JSON', msg: '画像须为对象' }] };
  if (obj.magic !== 'V1MMWX') errs.push({ field: 'magic', msg: '魔数须为 V1MMWX' });
  if (obj.headerLen !== 14) errs.push({ field: 'headerLen', msg: '头长度须为 14 字节' });
  if (['pbkdf2-hmac-sha1', 'scrypt', 'none'].indexOf(obj.kdf) < 0) errs.push({ field: 'kdf', msg: 'KDF 须为 pbkdf2-hmac-sha1 / scrypt / none' });
  if (obj.kdf !== 'none' && (!Number.isInteger(obj.iterations) || obj.iterations < 1)) errs.push({ field: 'iterations', msg: 'KDF 迭代次数须为正整数' });
  if (!Number.isInteger(obj.offset) || obj.offset < (Number.isInteger(obj.headerLen) ? obj.headerLen : 14)) errs.push({ field: 'offset', msg: '数据偏移须为 ≥ 头长度的整数' });
  return { ok: errs.length === 0, profile: errs.length ? null : obj, errors: errs };
}

/* 跨版本包对比（§32.2 对比视图）：按相对路径对齐；文本比行数，二进制只比大小；默认前 500 条 */
function wxDiffFiles(aFiles, bFiles, includeUnchanged){
  const a = aFiles || [], b = bFiles || [];
  const mapA = {}, mapB = {};
  a.forEach(f => { mapA[f.path] = f; });
  b.forEach(f => { mapB[f.path] = f; });
  const rows = [];
  let added = 0, removed = 0, modified = 0, unchanged = 0, sizeDelta = 0;
  Object.keys(mapA).forEach(path => {
    if (mapB[path]) return;
    const fa = mapA[path], binary = fa.type === 'bin';
    removed++; sizeDelta -= fa.size || 0;
    rows.push({ path, kind: 'removed', type: fa.type, binary, plus: 0, minus: binary ? 0 : (fa.lines || 0), sizeDelta: -(fa.size || 0), aSize: fa.size || 0, bSize: 0 });
  });
  Object.keys(mapB).forEach(path => {
    const fb = mapB[path], fa = mapA[path];
    if (!fa){
      const binary = fb.type === 'bin';
      added++; sizeDelta += fb.size || 0;
      rows.push({ path, kind: 'added', type: fb.type, binary, plus: binary ? 0 : (fb.lines || 0), minus: 0, sizeDelta: fb.size || 0, aSize: 0, bSize: fb.size || 0 });
      return;
    }
    if (fa.rev !== fb.rev || fa.size !== fb.size){
      const binary = fa.type === 'bin' || fb.type === 'bin';
      const plus = binary ? 0 : (typeof fb.plus === 'number' ? fb.plus : Math.max(0, (fb.lines || 0) - (fa.lines || 0)));
      const minus = binary ? 0 : (typeof fb.minus === 'number' ? fb.minus : Math.max(0, (fa.lines || 0) - (fb.lines || 0)));
      modified++; sizeDelta += (fb.size || 0) - (fa.size || 0);
      rows.push({ path, kind: 'modified', type: fb.type, binary, plus, minus, sizeDelta: (fb.size || 0) - (fa.size || 0), aSize: fa.size || 0, bSize: fb.size || 0 });
      return;
    }
    unchanged++;
    if (includeUnchanged) rows.push({ path, kind: 'unchanged', type: fb.type, binary: fb.type === 'bin', plus: 0, minus: 0, sizeDelta: 0, aSize: fa.size || 0, bSize: fb.size || 0 });
  });
  const order = { added: 0, modified: 1, removed: 2, unchanged: 3 };
  rows.sort((x, y) => (order[x.kind] - order[y.kind]) || x.path.localeCompare(y.path));
  return { rows: rows.slice(0, 500), total: rows.length, truncated: rows.length > 500, counts: { added, removed, modified, unchanged }, sizeDelta };
}

/* 源码查看辅助：取文本（原文 / 解码） */
function wxFileText(file, decoded){
  if (!file) return null;
  if (file.type === 'bin') return null;
  if (file.type === 'js' && file.raw) return decoded === false ? file.raw : (file.decoded || file.raw);
  return file.content || file.decoded || file.raw || '';
}

/* 十六进制转储（解码侧栏 Hex 视图） */
function wxHexDump(str){
  const s = String(str || '');
  const out = [];
  for (let i = 0; i < s.length && i < 256; i += 16){
    const chunk = s.slice(i, i + 16);
    const hex = chunk.split('').map(c => c.charCodeAt(0).toString(16).padStart(2, '0')).join(' ').padEnd(47, ' ');
    const txt = chunk.replace(/[^\x20-\x7e]/g, '.');
    out.push(i.toString(16).padStart(8, '0') + '  ' + hex + '  |' + txt + '|');
  }
  return out.join('\n');
}

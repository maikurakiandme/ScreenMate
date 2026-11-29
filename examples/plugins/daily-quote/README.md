# 每日一句（示例插件）

演示「联网取数据」的正确姿势：

1. 插件**自己不发请求**，走宿主的数据桥 `net.fetch`（manifest 里声明 `"permissions": ["net"]`）。
   宿主强制：只 http/https、禁内网地址（含 DNS 解析后的 IP）、手动跟随重定向且每跳重新校验、
   超时 ≤30s、响应 ≤2MB；用户可以在「设置 → 常规」里整个关掉网络代理。
2. **拉不到也要有内容**：断网时显示上次缓存 + 一行小字提示，副屏不能空着或报错。
3. **同一天只拉一次**（缓存按天存），别每次刷新都打扰接口。

## 接口

`https://v1.hitokoto.cn/?c=d&c=i&c=k&m=1&encode=json`（一言 API，公开、免密钥）。
换接口只要改 `index.js` 里的 `API` 常量。

## 注意

- 想用需要 Key 的接口，**不要**把 Key 写进插件设置（那是明文 JSON），
  也不要在插件里直接带 Key 请求（别的插件能伪造你的 pluginId）。
  正确做法见 `docs/design/12-token-usage-plugin.md`：manifest 声明 `secrets[]`，
  由宿主代持并用 `net.fetchSecret` 发请求。

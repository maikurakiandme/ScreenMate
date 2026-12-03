// 托盘提示演示（示例插件）：演示插件如何往**宿主**的托盘提示发布内容。
//
// 看点（docs/archive/25 + 29）：
//   · 托盘是宿主的能力：宿主负责排版、预算、显示顺序，插件只提供**内容**；
//   · 插件通过新桥方法 tray.publish 提交结构化分区（权限 "tray"）；
//   · 一次发布 = 本插件的**全量**分区（宿主会整体替换，不会留残影）；
//   · 宿主强制校验：分区数 ≤8、每分区条目 ≤20、文本 ≤64 字、颜色必须 #RRGGBB、百分比钳到 0..100；
//   · 来源 id 由宿主按桥调用身份确定，插件**不能**指定别人的来源。
//
// 注意：托盘提示需要仪表盘在跑（接管副屏时才有 WebView2），
// 所以这个示例在「未接管」时托盘里不会出现内容 —— 那是设计如此（正常模式只有宿主代取的数据）。
(function () {
  let timer = null;

  function pad(value) {
    return value < 10 ? "0" + value : String(value);
  }

  function timeText() {
    const now = new Date();
    return pad(now.getHours()) + ":" + pad(now.getMinutes()) + ":" + pad(now.getSeconds());
  }

  // 发布到托盘：一条纯文本条目（没有进度条）+ 一条带百分比的条目。
  async function publish(ctx) {
    const theme = (ctx.theme && ctx.theme.providers && ctx.theme.providers.clock) || {};
    const accent = theme.accent || "#4C8DFF";

    try {
      await ctx.bridge.call("tray.publish", {
        sections: [
          {
            id: "clock",
            title: theme.name || "本机时间",
            icon: "🕒",
            accent: accent,
            entries: [
              { label: "现在", text: timeText() },
              { label: "分钟", percent: new Date().getMinutes(), text: "（0-59）" },
            ],
          },
        ],
      });
    } catch (err) {
      // 发布失败不影响副屏卡片（托盘是锦上添花）。
      console.warn("[tray-demo] 发布失败", err);
    }
  }

  ScreenMate.register({
    init: function (ctx) {
      this.ctx = ctx;
      ctx.root.innerHTML =
        '<div class="tray-demo">' +
        '  <div class="td-title">托盘信息区演示</div>' +
        '  <div class="td-hint">接管副屏后，悬停任务栏里的 ScreenMate 图标 → 系统提示里会出现这段内容。</div>' +
        '  <div class="td-time"></div>' +
        '</div>';
      this.el = ctx.root.querySelector(".tray-demo");
    },

    start: function () {
      const ctx = this.ctx;
      const el = this.el;

      function tick() {
        el.querySelector(".td-time").textContent = "现在：" + timeText();
        publish(ctx);
      }

      tick();
      // 每 5 秒推一次（别太频繁：宿主会按内容变化重建浮窗）。
      timer = setInterval(tick, 5000);
    },

    onVisibilityChanged: function (visible) {
      if (visible) {
        publish(this.ctx);
      }
    },

    dispose: function () {
      if (timer) {
        clearInterval(timer);
        timer = null;
      }

      // 插件卸载/停用时把自己的内容从托盘里撤掉（宿主不会自动清理）。
      const ctx = this.ctx;
      if (ctx) {
        try {
          ctx.bridge.call("tray.clear", {});
        } catch (err) {
          // 清不清都行，宿主下次启动就没了。
        }
      }
    },
  });
})();

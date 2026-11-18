// 待办插件（内置）：清单存在插件设置里（settings.set 写数组），解锁光标后可勾选/新增。
// 注意：插件脚本要自包含——用 IIFE 包起来，避免顶层 let/const 与其他插件重名冲突。
(function () {
let items = [];
let adding = false;

function escapeHtml(text) {
  return String(text)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

async function load(ctx) {
  try {
    const saved = await ctx.bridge.call("settings.get");
    const raw = saved && saved.items;
    items = Array.isArray(raw)
      ? raw
          .filter(function (item) { return item && typeof item.text === "string"; })
          .map(function (item) { return { text: item.text, done: item.done === true }; })
      : [];
  } catch (err) {
    items = [];
  }
}

async function save(ctx) {
  try {
    await ctx.bridge.call("settings.set", { values: { items: items } });
  } catch (err) {
    // 存不上就算了，不打断显示。
  }
}

function render(ctx, el) {
  const done = items.filter(function (item) { return item.done; }).length;

  let rows = "";
  items.forEach(function (item, index) {
    rows += [
      '<div class="todo-row' + (item.done ? " done" : "") + '" data-index="' + index + '">',
      '<span class="todo-box">' + (item.done ? "✓" : "") + "</span>",
      '<span class="todo-text">' + escapeHtml(item.text) + "</span>",
      '<button class="todo-del" data-index="' + index + '">×</button>',
      "</div>",
    ].join("");
  });

  if (!items.length) {
    rows = '<div class="todo-empty">还没有待办，按住 Alt 解锁光标后点「＋ 添加」</div>';
  }

  el.innerHTML = [
    '<div class="todo-head"><span class="todo-title">待办</span><span class="todo-count">' + done + " / " + items.length + "</span></div>",
    '<div class="todo-list">' + rows + "</div>",
    adding
      ? '<div class="todo-add"><input class="todo-input" type="text" placeholder="要做什么？"><button class="todo-save">确定</button><button class="todo-cancel">取消</button></div>'
      : '<button class="todo-new">＋ 添加</button>',
  ].join("");

  bind(ctx, el);
}

function bind(ctx, el) {
  const newButton = el.querySelector(".todo-new");
  if (newButton) {
    newButton.addEventListener("click", function () {
      adding = true;
      render(ctx, el);
      const input = el.querySelector(".todo-input");
      if (input) {
        input.focus();
      }
    });
  }

  const saveButton = el.querySelector(".todo-save");
  if (saveButton) {
    saveButton.addEventListener("click", function () {
      const input = el.querySelector(".todo-input");
      const text = input ? input.value.trim() : "";
      if (text) {
        items.push({ text: text, done: false });
        save(ctx);
      }

      adding = false;
      render(ctx, el);
    });
  }

  const cancelButton = el.querySelector(".todo-cancel");
  if (cancelButton) {
    cancelButton.addEventListener("click", function () {
      adding = false;
      render(ctx, el);
    });
  }

  el.querySelectorAll(".todo-row").forEach(function (row) {
    row.addEventListener("click", function (event) {
      if (event.target.classList.contains("todo-del")) {
        return;
      }

      const index = parseInt(row.getAttribute("data-index"), 10);
      if (isNaN(index) || !items[index]) {
        return;
      }

      items[index].done = !items[index].done;
      save(ctx);
      render(ctx, el);
    });
  });

  el.querySelectorAll(".todo-del").forEach(function (button) {
    button.addEventListener("click", function (event) {
      event.stopPropagation();
      const index = parseInt(button.getAttribute("data-index"), 10);
      if (isNaN(index)) {
        return;
      }

      items.splice(index, 1);
      save(ctx);
      render(ctx, el);
    });
  });
}

ScreenMate.register({
  init: function (ctx) {
    this.ctx = ctx;
    ctx.root.innerHTML = '<div class="todo"></div>';
    this.el = ctx.root.querySelector(".todo");
  },

  start: function () {
    const self = this;
    load(this.ctx).then(function () { render(self.ctx, self.el); });
  },

  onSettingsChanged: function () {
    // 外部改了设置就重新读一次（自己写入的除外：save 之后会立即重渲染）。
    const self = this;
    load(this.ctx).then(function () { render(self.ctx, self.el); });
  },

  dispose: function () {},
});
})();

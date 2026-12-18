import type { App } from "../app";
import { describeError, uiVersion } from "../app";
import { validateDeviceName, validateServerKey } from "../lib/validation";
import { badge, button, field, formError, icon } from "../ui/components";
import { el } from "../ui/dom";

export function renderLogin(app: App): HTMLElement {
  const wrap = el("div", { class: "login-wrap" });
  const panel = el("div", { class: "login-panel" });

  const brand = el("div", { class: "login-brand" });
  const mark = el("div", { class: "brand-mark" });
  mark.appendChild(icon("logo", 24));
  brand.appendChild(mark);
  brand.appendChild(el("h1", { text: "NyanDesk 喵桌" }));
  brand.appendChild(el("p", { text: "Web 远程界面 · 使用服务器密钥登录" }));
  panel.appendChild(brand);

  const form = el("form", { class: "form", attrs: { novalidate: "" } });

  const nameInput = el("input", {
    class: "input",
    attrs: {
      type: "text",
      placeholder: "已登录服务器的设备名",
      autocomplete: "username",
      maxlength: "64",
      spellcheck: "false",
    },
  });
  const keyInput = el("input", {
    class: "input mono",
    attrs: {
      type: "password",
      placeholder: "114 位服务器密钥",
      autocomplete: "current-password",
      maxlength: "256",
      spellcheck: "false",
    },
  });

  const errorSlot = el("div", { class: "stack" });
  if (app.state.sessionError) {
    errorSlot.appendChild(formError(app.state.sessionError));
  }

  const submit = button("登录", { variant: "primary", icon: "lock", type: "submit" });

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    errorSlot.replaceChildren();

    const nameCheck = validateDeviceName(nameInput.value);
    if (!nameCheck.ok) {
      errorSlot.appendChild(formError(nameCheck.message ?? "设备名无效。"));
      nameInput.focus();
      return;
    }
    const keyCheck = validateServerKey(keyInput.value);
    if (!keyCheck.ok) {
      errorSlot.appendChild(formError(keyCheck.message ?? "服务器密钥无效。"));
      keyInput.focus();
      return;
    }

    submit.disabled = true;
    submit.textContent = "正在验证…";
    void app
      .webLogin(nameInput.value.trim(), keyInput.value)
      .catch((error: unknown) => {
        errorSlot.replaceChildren(formError(describeError(error)));
      })
      .finally(() => {
        submit.disabled = false;
        submit.textContent = "登录";
      });
  });

  form.appendChild(
    field("设备名", nameInput, "服务器尚无设备时使用兜底设备名 xiaoluo114514QAQ。"),
  );
  form.appendChild(field("服务器密钥", keyInput, "服务器首次启动时打印一次；不会保存在浏览器。"));
  form.appendChild(submit);
  form.appendChild(errorSlot);
  panel.appendChild(form);

  const row = el("div", { class: "row" });
  row.appendChild(badge("HttpOnly Cookie", "success"));
  row.appendChild(badge("4 小时绝对过期", "accent"));
  row.appendChild(badge("5 次/分钟/IP", "neutral"));
  panel.appendChild(row);

  panel.appendChild(
    el("p", {
      class: "login-note",
      text: "登录由服务端校验服务器密钥；失败响应不区分设备名与密钥错误。会话仅保存在服务端与 HttpOnly Cookie 中，不写入 localStorage。",
    }),
  );

  panel.appendChild(
    el("p", {
      class: "login-note",
      text: `NyanDesk Web UI ${uiVersion()} · ${window.location.origin}`,
    }),
  );

  wrap.appendChild(panel);
  return wrap;
}

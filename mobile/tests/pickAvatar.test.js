import { test, beforeEach } from "node:test";
import assert from "node:assert/strict";
import { registerHooks } from "node:module";

// Giả lập các module native để kiểm logic chọn ảnh bằng node:test, không cần thiết bị.
const mocks = {
  "react-native": "export const Alert = { alert: (...args) => globalThis.__avatar.alert(...args) };",
  "expo-image-picker": `
    export const requestCameraPermissionsAsync = () => globalThis.__avatar.permission();
    export const launchCameraAsync = (options) => globalThis.__avatar.camera(options);
    export const launchImageLibraryAsync = (options) => globalThis.__avatar.library(options);`,
  "expo-image-manipulator": `
    export const SaveFormat = { JPEG: "jpeg" };
    export const ImageManipulator = { manipulate: (uri) => globalThis.__avatar.manipulate(uri) };`,
};
registerHooks({
  resolve(specifier, context, nextResolve) {
    return mocks[specifier]
      ? { url: `mock:${specifier}`, shortCircuit: true }
      : nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    return url.startsWith("mock:")
      ? { format: "module", source: mocks[url.slice(5)], shortCircuit: true }
      : nextLoad(url, context);
  },
});
const { pickAvatar } = await import("../src/helpers/pickAvatar.js");

let log;
let choose;
function reset(overrides = {}) {
  log = { alerts: [], camera: [], library: [], processed: [], resize: [], save: [] };
  globalThis.__avatar = {
    alert: (title, message, buttons, options) => {
      log.alerts.push(title);
      if (buttons) choose(buttons, options);
    },
    permission: async () => ({ status: "granted" }),
    camera: async (options) => {
      log.camera.push(options);
      return { canceled: false, assets: [{ uri: "file://camera.heic" }] };
    },
    library: async (options) => {
      log.library.push(options);
      return { canceled: false, assets: [{ uri: "file://library.png" }] };
    },
    manipulate: (uri) => {
      log.processed.push(uri);
      return {
        resize: (size) => log.resize.push(size),
        renderAsync: async () => ({
          saveAsync: async (options) => {
            log.save.push(options);
            return { uri: `${uri}.processed.jpg` };
          },
        }),
      };
    },
    ...overrides,
  };
}
const press = (label) => (buttons) => buttons.find((b) => b.text === label).onPress();
beforeEach(() => reset());

test("UTCID01 chụp ảnh: resize rộng 512, lưu JPEG nén 0.85, trả URI đã xử lý", async () => {
  choose = press("Chụp ảnh");
  assert.equal(await pickAvatar(), "file://camera.heic.processed.jpg");
  assert.equal(log.camera.length, 1);
  assert.equal(log.library.length, 0);
  assert.deepEqual(log.resize, [{ width: 512 }]);
  assert.deepEqual(log.save, [{ format: "jpeg", compress: 0.85 }]);
});

test("UTCID02 chọn thư viện: chỉ ảnh, cắt vuông, trả URI JPEG đã xử lý", async () => {
  choose = press("Chọn từ thư viện");
  assert.equal(await pickAvatar(), "file://library.png.processed.jpg");
  assert.deepEqual(log.library[0].mediaTypes, ["images"]);
  assert.equal(log.library[0].allowsEditing, true);
  assert.deepEqual(log.library[0].aspect, [1, 1]);
  assert.equal(log.camera.length, 0);
});

test("UTCID03 từ chối quyền camera: cảnh báo, trả null, không chụp và không xử lý ảnh", async () => {
  reset({ permission: async () => ({ status: "denied" }) });
  choose = press("Chụp ảnh");
  assert.equal(await pickAvatar(), null);
  assert.deepEqual(log.alerts, ["Chọn ảnh đại diện", "Cần quyền camera"]);
  assert.equal(log.camera.length, 0);
  assert.equal(log.processed.length, 0);
});

test("UTCID04 hủy, đóng hộp thoại, hủy trình chọn hoặc lỗi xử lý đều trả null", async () => {
  choose = press("Hủy");
  assert.equal(await pickAvatar(), null);
  choose = (_buttons, options) => options.onDismiss();
  assert.equal(await pickAvatar(), null);
  reset({ library: async () => ({ canceled: true }) });
  choose = press("Chọn từ thư viện");
  assert.equal(await pickAvatar(), null);
  assert.equal(log.processed.length, 0);
  reset({ camera: async () => { throw new Error("camera lỗi"); } });
  choose = press("Chụp ảnh");
  assert.equal(await pickAvatar(), null);
  reset({ manipulate: () => { throw new Error("xử lý ảnh lỗi"); } });
  choose = press("Chọn từ thư viện");
  assert.equal(await pickAvatar(), null);
});

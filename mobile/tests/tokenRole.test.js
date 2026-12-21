import test from "node:test";
import assert from "node:assert/strict";
import { roleFromToken } from "../src/helpers/tokenRole.js";

const part = (o) => Buffer.from(JSON.stringify(o)).toString("base64url");
const token = (payload) => `${part({ alg: "HS256" })}.${part(payload)}.sig`;

test("đọc vai trò từ claim dạng URI dài và dạng ngắn", () => {
  assert.equal(roleFromToken(token({ "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "DRIVER" })), "DRIVER");
  assert.equal(roleFromToken(token({ role: "DEPOT_EMPLOYEE", name: "Nguyễn Văn Á" })), "DEPOT_EMPLOYEE");
});

test("token hỏng hoặc không có vai trò thì trả null", () => {
  assert.equal(roleFromToken("abc"), null);
  assert.equal(roleFromToken(token({ sub: "1" })), null);
  assert.equal(roleFromToken(undefined), null);
});

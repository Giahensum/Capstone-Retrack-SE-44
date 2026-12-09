import test from "node:test";
import assert from "node:assert/strict";
import { qualityGrade } from "./qualityGrade.js";

test("phẩm cấp A, B, C theo độ tinh khiết và tạp chất", () => {
  assert.equal(qualityGrade(98, 1), "A");
  assert.equal(qualityGrade(95, 2), "A");
  assert.equal(qualityGrade(95, 2.01), "B");
  assert.equal(qualityGrade(94.99, 1), "B");
  assert.equal(qualityGrade(70, 10), "B");
  assert.equal(qualityGrade(69.99, 1), "C");
  assert.equal(qualityGrade(90, 10.01), "C");
});

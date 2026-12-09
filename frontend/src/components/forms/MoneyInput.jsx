import { forwardRef, useLayoutEffect, useRef } from 'react';
import { moneyInputText, moneyEditValue, moneyCaret, parseMoneyInput } from '@/lib/moneyInput';
import { fieldLabel, fieldProblem } from './formValidation';

// Chỉ thay cách trình bày. Callback và FormData luôn nhận chuỗi số gốc.
const MoneyInput = forwardRef(function MoneyInput({ value, onChange, onBlur, min, max, step, type = 'number', name, ...props }, forwardedRef) {
  const ref = useRef(null), caret = useRef(null);
  const raw = String(value ?? ''), display = moneyInputText(raw);
  const numericStep = step ?? (type === 'number' ? '1' : 'any');
  function validate(node, next) {
    if (!node) return;
    const numeric = document.createElement('input');
    numeric.type = 'number'; numeric.required = !!props.required;
    if (min != null) numeric.min = String(min);
    if (max != null) numeric.max = String(max);
    numeric.step = String(numericStep); numeric.value = next;
    numeric.dataset.fieldLabel = fieldLabel(node);
    const syntax = next !== '' && !/^-?\d+(?:\.\d+)?$/.test(next);
    const problem = syntax ? `${fieldLabel(node)}: nhập số tiền hợp lệ.` : fieldProblem(numeric);
    node.setCustomValidity(problem || '');
    if (problem) node.dataset.validationError = problem; else delete node.dataset.validationError;
    node.dataset.moneyRaw = next;
  }
  useLayoutEffect(() => {
    const node = ref.current; validate(node, raw);
    if (caret.current != null && document.activeElement === node) {
      const position = moneyCaret(display, caret.current); node.setSelectionRange(position, position);
    }
    caret.current = null;
  });
  useLayoutEffect(() => {
    const node = ref.current, form = node?.form;
    if (!form || !name) return;
    const fill = event => { if (!node.disabled && !node.closest('fieldset:disabled')) event.formData.set(name, node.dataset.moneyRaw ?? ''); };
    form.addEventListener('formdata', fill); return () => form.removeEventListener('formdata', fill);
  }, [name]);
  function rawEvent(event, next) {
    const wrap = node => new Proxy(node, { get(target, key) {
      if (key === 'value') return next;
      if (key === 'valueAsNumber') return next === '' ? NaN : Number(next);
      const property = Reflect.get(target, key, target); return typeof property === 'function' ? property.bind(target) : property;
    } });
    return { ...event, target: wrap(event.target), currentTarget: wrap(event.currentTarget),
      preventDefault: () => event.preventDefault(), stopPropagation: () => event.stopPropagation() };
  }
  return <input {...props} placeholder={/^\d+(?:\.\d+)?$/.test(props.placeholder ?? '') ? moneyInputText(props.placeholder) : props.placeholder} name={name} ref={node => { ref.current = node; if (typeof forwardedRef === 'function') forwardedRef(node); else if (forwardedRef) forwardedRef.current = node; }}
    type="text" inputMode="decimal" data-money-input autoComplete={props.autoComplete ?? 'off'} value={display}
    onChange={event => {
      const node = event.currentTarget; let text = node.value, end = node.selectionStart ?? text.length;
      // Xóa tại dấu nhóm thì xóa luôn chữ số trước/sau, tránh con trỏ bị kẹt.
      if (event.nativeEvent.inputType?.startsWith('delete') && text.length === display.length - 1 && display[end] === '.' && text === display.slice(0, end) + display.slice(end + 1)) {
        if (event.nativeEvent.inputType === 'deleteContentBackward' && end > 0) { text = text.slice(0, end - 1) + text.slice(end); end--; }
        else if (event.nativeEvent.inputType === 'deleteContentForward') text = text.slice(0, end) + text.slice(end + 1);
      }
      const next = (event.nativeEvent.inputType?.startsWith('delete')
        ? parseMoneyInput(text.replace(/\./g, '')) : moneyEditValue(text, display)) ?? text;
      caret.current = text.slice(0, end).replace(/\./g, '').length;
      validate(node, next); onChange?.(rawEvent(event, next));
    }} onBlur={event => { validate(event.currentTarget, raw); onBlur?.(rawEvent(event, raw)); }} />;
});
export default MoneyInput;

import { TextInput } from 'react-native';
import { useRef } from 'react';
import { moneyInputText, moneyEditValue, parseMoneyInput } from '../../helpers/moneyInput';

// Chỉ hiển thị dấu phân cách; callback giữ chuỗi chữ số cho parsePrice/validation cũ.
export default function MoneyTextInput({ value, onChangeText, maxLength, ...props }) {
  const lastKey = useRef(null);
  const display = moneyInputText(value);
  return <TextInput {...props} keyboardType={props.keyboardType ?? 'number-pad'} value={display}
    maxLength={maxLength == null ? undefined : maxLength + Math.floor((maxLength - 1) / 3)}
    onKeyPress={event => { lastKey.current = event.nativeEvent.key; props.onKeyPress?.(event); }}
    onChangeText={text => {
      const deleting = lastKey.current === 'Backspace'; lastKey.current = null;
      if (deleting && text.length === display.length - 1) {
        let index = 0; while (index < text.length && text[index] === display[index]) index++;
        if (display[index] === '.' && index > 0) text = text.slice(0, index - 1) + text.slice(index);
      }
      const raw = deleting ? parseMoneyInput(text.replace(/\./g, '')) : moneyEditValue(text, display);
      if (raw == null || maxLength != null && raw.length > maxLength) return;
      onChangeText?.(raw);
    }} />;
}

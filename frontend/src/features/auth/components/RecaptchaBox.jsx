import { forwardRef, useEffect, useImperativeHandle, useRef, useState } from 'react';

export const RECAPTCHA_SITE_KEY = (import.meta.env.VITE_RECAPTCHA_SITE_KEY || '').trim();
export const isRecaptchaConfigured = Boolean(RECAPTCHA_SITE_KEY);

let recaptchaScriptPromise = null;

function loadRecaptchaScript() {
  if (typeof window === 'undefined') return Promise.resolve(null);
  if (window.grecaptcha && typeof window.grecaptcha.render === 'function') {
    return Promise.resolve(window.grecaptcha);
  }
  if (recaptchaScriptPromise) return recaptchaScriptPromise;

  recaptchaScriptPromise = new Promise((resolve, reject) => {
    const callbackName = '__retrackRecaptchaOnLoad';
    window[callbackName] = () => {
      resolve(window.grecaptcha);
    };

    const existing = document.querySelector('script[data-retrack-recaptcha="true"]');
    if (existing) {
      existing.addEventListener('error', () => reject(new Error('Không tải được Google reCAPTCHA.')));
      return;
    }

    const script = document.createElement('script');
    script.src = `https://www.google.com/recaptcha/api.js?onload=${callbackName}&render=explicit&hl=vi`;
    script.async = true;
    script.defer = true;
    script.setAttribute('data-retrack-recaptcha', 'true');
    script.onerror = () => {
      recaptchaScriptPromise = null;
      reject(new Error('Không thể tải Google reCAPTCHA. Vui lòng kiểm tra kết nối mạng hoặc trình chặn quảng cáo.'));
    };
    document.head.appendChild(script);
  });

  return recaptchaScriptPromise;
}

const RecaptchaBox = forwardRef(function RecaptchaBox({ onChange }, ref) {
  const hostRef = useRef(null);
  const widgetIdRef = useRef(null);
  const onChangeRef = useRef(onChange);
  const [loadError, setLoadError] = useState('');

  useEffect(() => {
    onChangeRef.current = onChange;
  }, [onChange]);

  useImperativeHandle(
    ref,
    () => ({
      reset() {
        if (widgetIdRef.current !== null && window.grecaptcha?.reset) {
          try {
            window.grecaptcha.reset(widgetIdRef.current);
          } catch {
            // Bỏ qua nếu widget chưa sẵn sàng
          }
        }
        onChangeRef.current?.(null);
      },
    }),
    []
  );

  useEffect(() => {
    if (!isRecaptchaConfigured || !hostRef.current) return undefined;

    let cancelled = false;
    const container = hostRef.current;
    const mountEl = document.createElement('div');
    container.innerHTML = '';
    container.appendChild(mountEl);

    loadRecaptchaScript()
      .then((grecaptcha) => {
        if (cancelled || !grecaptcha) return;
        grecaptcha.ready(() => {
          if (cancelled) return;
          try {
            widgetIdRef.current = grecaptcha.render(mountEl, {
              sitekey: RECAPTCHA_SITE_KEY,
              theme: 'light',
              callback: (token) => onChangeRef.current?.(token || null),
              'expired-callback': () => onChangeRef.current?.(null),
              'error-callback': () => onChangeRef.current?.(null),
            });
          } catch {
            setLoadError('Không thể khởi tạo khung xác thực CAPTCHA.');
          }
        });
      })
      .catch((err) => {
        if (!cancelled) {
          setLoadError(err?.message || 'Không thể tải Google reCAPTCHA.');
        }
      });

    return () => {
      cancelled = true;
      widgetIdRef.current = null;
      container.innerHTML = '';
    };
  }, []);

  if (!isRecaptchaConfigured) return null;

  return (
    <div className="flex flex-col items-center justify-center pt-1">
      <div ref={hostRef} className="min-h-[78px] flex items-center justify-center" />
      {loadError && (
        <p className="text-xs text-red-600 text-center mt-1 font-medium">{loadError}</p>
      )}
    </div>
  );
});

export default RecaptchaBox;


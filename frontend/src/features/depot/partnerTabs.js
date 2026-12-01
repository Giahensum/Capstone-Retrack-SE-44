export function initialPartnerTab(params) {
  if (params.get('esign') === 'return') return 'requests';
  return ['demand', 'list', 'requests'].includes(params.get('tab')) ? params.get('tab') : 'demand';
}

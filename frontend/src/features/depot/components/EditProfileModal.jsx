import { Form, Input, Textarea } from '@/components/forms/ValidatedForm';
import { profileProblems, phonePattern, phoneMessage } from './depotFormRules';
import { useState } from 'react';
import { useDepotMutation } from '../depotApi';
import { Dialog, MutationError, inputClass, buttonClass } from './DepotUI';
import DepotLocationPicker from './DepotLocationPicker';
export default function EditProfileModal({ profile, onClose }) {
  const [form, setForm] = useState({ ...profile, latitude: profile.latitude ?? '', longitude: profile.longitude ?? '' });
  const [checkedAddress, setCheckedAddress] = useState(profile.address?.trim() ?? '');
  const [locating, setLocating] = useState(false);
  const needsReview = checkedAddress !== (form.address?.trim() ?? '');
  const chooseLocation = coordinates => {
    setCheckedAddress(form.address?.trim() ?? '');
    setForm(previous => ({ ...previous, ...coordinates }));
  };
  const save = useDepotMutation('put', 'profile', onClose);
  return <Dialog title="Chỉnh sửa hồ sơ kho vựa" busy={save.isPending || locating} onClose={onClose}><Form validate={profileProblems} className="space-y-4" onSubmit={(e) => {e.preventDefault(); if (needsReview || locating || save.isPending) return; save.mutate({body:{...form, latitude:form.latitude === '' ? null : Number(form.latitude), longitude:form.longitude === '' ? null : Number(form.longitude)}});}}>
    {[["name","Tên kho vựa"],["address","Địa chỉ"],["contactPhone","Số điện thoại"],["taxCode","Mã số thuế"]].map(([key,label]) => <label key={key} className="block">{label}<Input name={key} className={inputClass} disabled={save.isPending || locating} value={form[key] ?? ''} required={['name','address'].includes(key)} maxLength={{name:255,address:1000,contactPhone:20,taxCode:50}[key]} type={key === 'contactPhone' ? 'tel' : 'text'} pattern={key === 'contactPhone' ? phonePattern : undefined} data-pattern-message={phoneMessage} onChange={(e) => setForm({...form,[key]:e.target.value})}/></label>)}
    <DepotLocationPicker latitude={form.latitude} longitude={form.longitude} onChange={chooseLocation} disabled={save.isPending} onLocatingChange={setLocating} needsReview={needsReview} />
    <label className="block">Mô tả kho vựa<Textarea maxLength={2000} className={inputClass} value={form.description ?? ''} onChange={(e)=>setForm({...form,description:e.target.value})}/></label>
    <MutationError mutation={save}/><button className={buttonClass} disabled={save.isPending || locating || needsReview}>{save.isPending?'Đang lưu…':'Lưu thay đổi'}</button>
  </Form></Dialog>;
}

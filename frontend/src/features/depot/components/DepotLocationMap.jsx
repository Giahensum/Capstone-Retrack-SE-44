import { useEffect, useState } from 'react';
import { MapContainer, TileLayer, CircleMarker, useMapEvents } from 'react-leaflet';
import 'leaflet/dist/leaflet.css';

function LocationEvents({ position, onSelect, disabled }) {
  const map = useMapEvents({
    click: event => { if (!disabled) onSelect({ latitude: event.latlng.lat, longitude: event.latlng.wrap().lng }); },
  });
  const latitude = position?.[0], longitude = position?.[1];
  useEffect(() => {
    map.invalidateSize({ animate: false });
    if (latitude != null && longitude != null) map.setView([latitude, longitude], Math.max(map.getZoom(), 15), { animate: false });
  }, [map, latitude, longitude]);
  return position ? <CircleMarker center={position} radius={10} pathOptions={{ color: '#446900', fillColor: '#a3e635', fillOpacity: 1, weight: 3 }} /> : null;
}

export default function DepotLocationMap({ position, onSelect, disabled }) {
  const [tileError, setTileError] = useState(false);
  return <>
    <div className="relative isolate z-0 overflow-hidden rounded-xl border border-d-border-subtle" aria-label="Bản đồ chọn vị trí kho">
      <MapContainer center={position ?? [16.0544, 108.2022]} zoom={position ? 16 : 12} scrollWheelZoom={false} zoomAnimation={false} fadeAnimation={false} markerZoomAnimation={false} style={{ height: 260, width: '100%' }}>
        <TileLayer attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors' url="https://tile.openstreetmap.org/{z}/{x}/{y}.png" eventHandlers={{ tileerror: () => setTileError(true) }} />
        <LocationEvents position={position} onSelect={onSelect} disabled={disabled} />
      </MapContainer>
    </div>
    {tileError && <p role="status" className="text-sm text-d-on-surface-variant">Chưa tải được nền bản đồ. Kiểm tra mạng hoặc dùng vị trí hiện tại / tọa độ bên dưới.</p>}
  </>;
}

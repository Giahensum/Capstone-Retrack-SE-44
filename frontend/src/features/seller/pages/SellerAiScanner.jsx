import { useState, useRef, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import toast from 'react-hot-toast';
import { sellerApi } from '../api';
import { MaterialIcon } from '@/features/depot/components/DepotIcon';
import GoongAutocomplete from '@/components/ui/GoongAutocomplete';
import {
  Loader2, Camera, Upload, Sparkles, RefreshCw, ArrowRight,
  CheckCircle2, AlertTriangle, ShieldCheck, Check, Layers,
  MapPin, Scale, Award, Truck, Store, Calculator,
  ChevronDown, ChevronUp, Coins, Info, Lightbulb,
  Eye, EyeOff, RotateCcw, CalendarClock, Lock,
} from 'lucide-react';
import {
  normalizeAiPredictions,
  buildLogicalOrderDescription,
  isCollectibleWasteItem,
  hasCollectibleMixedItems,
} from '../aiWasteMetadata';
import {
  calculateDepotsDistanceWithGoong,
  calculateSmartPriceRecommendation,
  calculateMixedPilePricingRecommendation,
  getDepotPublishedPrice,
  QUALITY_CONDITIONS,
  FULFILLMENT_METHODS,
} from '../pricingRecommendation';
import PriceForecastWidget from '../components/PriceForecastWidget';

const stripVietnameseAccents = (str = '') =>
  String(str)
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '');

const SHORT_BOX_LABELS = {
  plastic: 'Nhua PET',
  metal: 'Kim loai / Lon',
  'green-glass': 'Thuy tinh xanh',
  'white-glass': 'Thuy tinh trang',
  'brown-glass': 'Thuy tinh nau',
  cardboard: 'Bia Carton',
  paper: 'Giay / Sach bao',
  battery: 'Pin / Dien tu',
  clothes: 'Vai / Quan ao',
  shoes: 'Giay dep cu',
  biological: 'Rac huu co',
  trash: 'Rac khac',
};

const DEMO_SAMPLES = [
  {
    id: 'carton_box',
    title: 'Chai nhựa PET đơn lẻ (Thực tế)',
    category: 'plastic',
    icon: 'category',
    url: '/samples/exi.jpg',
    mode: 'single',
  },
  {
    id: 'mixed_pile_demo',
    title: 'Thùng phế liệu hỗn hợp: Thủy tinh + Nhựa + Lon',
    category: 'mixed_pile',
    icon: 'layers',
    url: '/samples/mixed_pile_high_conf.jpg',
    mode: 'mixed_pile',
  },
  {
    id: 'mixed_plastic_metal',
    title: 'Đống hỗn hợp: Chai lọ + Vỏ lon thực tế',
    category: 'mixed_pile',
    icon: 'layers',
    url: '/samples/mixed_plastic_metal.jpg',
    mode: 'mixed_pile',
  },
];

export default function SellerAiScanner() {
  const navigate = useNavigate();
  const fileInputRef = useRef(null);
  const videoRef = useRef(null);
  const canvasRef = useRef(null);
  const scanModeRef = useRef('single');
  const scanReqIdRef = useRef(0);

  const [activeTab, setActiveTab] = useState('upload'); // 'upload' | 'camera'
  const [scanMode, setScanMode] = useState('single'); // 'single' | 'mixed_pile'

  const updateScanMode = (nextMode) => {
    scanModeRef.current = nextMode;
    setScanMode(nextMode);
  };
  const [cameraActive, setCameraActive] = useState(false);
  const [cameraLoading, setCameraLoading] = useState(false);
  const [selectedImage, setSelectedImage] = useState(null); // { file, preview, base64 }
  const [isScanning, setIsScanning] = useState(false);
  const [aiResult, setAiResult] = useState(null);
  const [selectedPredictionIndex, setSelectedPredictionIndex] = useState(0);
  const [aiStatus, setAiStatus] = useState(null);

  // Multi-box interaction state for mixed pile
  const [hoveredBoxId, setHoveredBoxId] = useState(null);
  const [hiddenBoxIds, setHiddenBoxIds] = useState(new Set());
  const [manualShares, setManualShares] = useState({}); // { [boxId]: number }

  // ── Smart Price Recommendation inputs & state ──
  const [userLocation, setUserLocation] = useState({ address: '', lat: null, lng: null });
  const [estimatedWeight, setEstimatedWeight] = useState(10);
  const [qualityCondition, setQualityCondition] = useState('STANDARD'); // 'CLEAN_COMPACTED' | 'STANDARD' | 'DIRTY_MIXED'
  const [fulfillmentMethod, setFulfillmentMethod] = useState('DOORSTEP'); // 'DOORSTEP' | 'DROP_OFF'
  const [depotsList, setDepotsList] = useState([]);
  const [nearestDepot, setNearestDepot] = useState(null);
  const [selectedDepotId, setSelectedDepotId] = useState(null); // null = chưa cố định kho (tùy chọn)
  const [showAllDepots, setShowAllDepots] = useState(false);
  const [isCalculatingDistance, setIsCalculatingDistance] = useState(false);
  const [showPricingBreakdown, setShowPricingBreakdown] = useState(false);

  // Check AI Service status on mount
  useEffect(() => {
    sellerApi.getAiStatus()
      .then((res) => setAiStatus(res))
      .catch(() => setAiStatus({ status: 'offline' }));
  }, []);

  // Tự động tải địa chỉ từ Profile người bán và danh sách kho vựa hoạt động
  useEffect(() => {
    sellerApi.getProfile()
      .then((profile) => {
        if (profile?.address) {
          setUserLocation({
            address: profile.address,
            lat: profile.latitude ?? null,
            lng: profile.longitude ?? null,
          });
          loadNearbyDepots(profile.latitude ?? null, profile.longitude ?? null);
        } else {
          loadNearbyDepots(null, null);
        }
      })
      .catch(() => {
        loadNearbyDepots(null, null);
      });
  }, []);

  const loadNearbyDepots = async (lat, lng) => {
    setIsCalculatingDistance(lat != null && lng != null);
    try {
      const rawDepots = await sellerApi.getNearbyDepots(lat, lng);
      const sorted = (lat != null && lng != null)
        ? await calculateDepotsDistanceWithGoong(rawDepots, lat, lng)
        : (rawDepots || []);
      setDepotsList(sorted);
      setNearestDepot(sorted.length > 0 ? sorted[0] : null);
      setSelectedDepotId((prevId) => (prevId && sorted.some((d) => d.id === prevId) ? prevId : null));
    } catch (err) {
      console.warn('Lỗi tải danh sách kho vựa:', err);
    } finally {
      setIsCalculatingDistance(false);
    }
  };

  const handleLocationSelect = ({ address, lat, lng }) => {
    setUserLocation({ address, lat, lng });
    if (lat != null && lng != null) {
      loadNearbyDepots(lat, lng);
    }
  };

  // Handle Camera Stream
  useEffect(() => {
    if (activeTab === 'camera' && !selectedImage && !aiResult) {
      startCamera();
    } else {
      stopCamera();
    }
    return () => {
      stopCamera();
    };
  }, [activeTab, selectedImage, aiResult]);

  const startCamera = async () => {
    setCameraLoading(true);
    try {
      if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
        toast.error('Trình duyệt không hỗ trợ truy cập Camera');
        setActiveTab('upload');
        setCameraLoading(false);
        return;
      }
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: 'environment', width: { ideal: 1280 }, height: { ideal: 720 } },
        audio: false,
      });
      if (videoRef.current) {
        videoRef.current.srcObject = stream;
        videoRef.current.play();
        setCameraActive(true);
      }
    } catch (err) {
      console.warn('Camera access denied or unavailable:', err);
      toast.error('Không thể mở Camera. Vui lòng cho phép quyền hoặc dùng chế độ Tải ảnh');
      setActiveTab('upload');
    } finally {
      setCameraLoading(false);
    }
  };

  const stopCamera = () => {
    if (videoRef.current && videoRef.current.srcObject) {
      const stream = videoRef.current.srcObject;
      const tracks = stream.getTracks();
      tracks.forEach((track) => track.stop());
      videoRef.current.srcObject = null;
    }
    setCameraActive(false);
  };

  // Capture Frame from Camera
  const capturePhoto = () => {
    if (!videoRef.current || !canvasRef.current) return;
    const video = videoRef.current;
    const canvas = canvasRef.current;
    canvas.width = video.videoWidth || 640;
    canvas.height = video.videoHeight || 480;
    const ctx = canvas.getContext('2d');
    ctx.drawImage(video, 0, 0, canvas.width, canvas.height);

    const base64 = canvas.toDataURL('image/jpeg', 0.9);
    stopCamera();

    // Convert to Blob & File
    canvas.toBlob((blob) => {
      const file = new File([blob], `ai_snap_${Date.now()}.jpg`, { type: 'image/jpeg' });
      const currentMode = scanModeRef.current;
      setSelectedImage({
        file,
        preview: base64,
        base64,
      });
      runScan(file, base64, currentMode);
    }, 'image/jpeg', 0.9);
  };

  const processSelectedFile = (file) => {
    if (!file) return;
    if (!file.type.startsWith('image/')) {
      toast.error('Vui lòng chọn tệp hình ảnh hợp lệ (JPG, PNG, WebP)');
      return;
    }

    const reader = new FileReader();
    reader.onload = (event) => {
      const base64 = event.target.result;
      const currentMode = scanModeRef.current;
      setSelectedImage({
        file,
        preview: URL.createObjectURL(file),
        base64,
      });
      runScan(file, base64, currentMode);
    };
    reader.readAsDataURL(file);
  };

  // Handle File Upload from disk
  const handleFileSelect = (e) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    processSelectedFile(file);
  };

  // Run AI Scan (có chống ghi đè kết quả cũ khi người dùng chuyển đổi chế độ nhanh)
  const runScan = async (file, base64, modeToUse = scanModeRef.current) => {
    const reqId = ++scanReqIdRef.current;
    setIsScanning(true);
    setAiResult(null);

    try {
      let res;
      if (file) {
        res = await sellerApi.classifyAiImage(file, false, modeToUse);
      } else if (base64) {
        res = await sellerApi.classifyAiBase64(base64, false, modeToUse);
      }

      if (reqId !== scanReqIdRef.current) return;

      if (res && (res.primary_class || res.detected_objects?.length > 0)) {
        if (modeToUse === 'mixed_pile' && (!res.detected_objects || res.detected_objects.length === 0)) {
          toast.error(
            'Backend API bạn đang mở chưa cập nhật chế độ Đa vật thể. Hãy mở đúng địa chỉ http://localhost:5173!',
            { duration: 6000 },
          );
          setAiResult(res);
          return;
        }

        setAiResult(res);
        setSelectedPredictionIndex(0);
        if (res.scan_mode === 'mixed_pile' || modeToUse === 'mixed_pile') {
          updateScanMode('mixed_pile');
          toast.success(`Đã nhận diện đống phế liệu hỗn hợp (${res.detected_objects?.length || 0} vật thể)! 🎉`);
        } else {
          updateScanMode('single');
          toast.success(`Đã nhận diện: ${res.name_vi} (${res.confidence}%) 🎉`);
        }
      } else {
        toast.error('Không thể xác định loại phế liệu. Vui lòng thử góc chụp rõ hơn.');
      }
    } catch (err) {
      if (reqId !== scanReqIdRef.current) return;
      console.error('AI Scan error:', err);
      const msg = err?.response?.data?.message || err?.message || 'Có lỗi khi phân tích ảnh AI.';
      toast.error(msg);
    } finally {
      if (reqId === scanReqIdRef.current) {
        setIsScanning(false);
      }
    }
  };

  // Reset Scanner
  const resetScanner = () => {
    setSelectedImage(null);
    setAiResult(null);
    setSelectedPredictionIndex(0);
    setIsScanning(false);
    setHoveredBoxId(null);
    setHiddenBoxIds(new Set());
    setManualShares({});
    if (activeTab === 'camera') {
      setTimeout(() => startCamera(), 100);
    }
  };

  // Toggle Visibility of a Bounding Box
  const toggleBoxVisibility = (boxId) => {
    setHiddenBoxIds((prev) => {
      const next = new Set(prev);
      if (next.has(boxId)) {
        next.delete(boxId);
      } else {
        next.add(boxId);
      }
      return next;
    });
  };

  // Cập nhật tỷ lệ % thủ công cho từng vật thể trong đống phế liệu
  const handleUpdateShare = (itemId, newPercent) => {
    setManualShares((prev) => ({
      ...prev,
      [itemId]: Math.max(1, Math.min(99, Number(newPercent))),
    }));
  };

  // Hoàn tác về tỷ lệ chuẩn hóa vật lý ban đầu từ AI
  const handleResetManualShares = () => {
    setManualShares({});
    toast.success('Đã hoàn tác về tỷ lệ chuẩn hóa vật lý ban đầu từ AI');
  };

  // Handle Quick Demo Sample selection
  const handleSelectSample = async (sample) => {
    try {
      setIsScanning(true);
      const targetMode = sample.mode || 'single';
      updateScanMode(targetMode);
      const res = await fetch(sample.url);
      const blob = await res.blob();
      const file = new File([blob], `${sample.id}.jpg`, { type: 'image/jpeg' });
      const preview = URL.createObjectURL(blob);
      setSelectedImage({
        file,
        preview,
        base64: null,
      });
      runScan(file, null, targetMode);
    } catch (err) {
      console.error(err);
      toast.error('Không thể tải ảnh mẫu thử nghiệm');
      setIsScanning(false);
    }
  };

  // Transfer AI Result to Create Request
  const handleProceedToCreateRequest = (targetItem = null, customPrice = null, overrideDepot = null, options = {}) => {
    if (!aiResult) return;

    const focusSchedule = Boolean(options?.focusSchedule);
    const chosenDepot = overrideDepot || depotsList.find((d) => d.id === selectedDepotId) || null;
    const pricingDepot = chosenDepot || nearestDepot;

    // Chế độ 2: Đống phế liệu hỗn hợp (Mixed Pile)
    if (scanMode === 'mixed_pile' || aiResult.scan_mode === 'mixed_pile') {
      const effectiveObjects = (aiResult.detected_objects || []).map((obj) => ({
        ...obj,
        estimated_share_percent: manualShares[obj.id] ?? obj.estimated_share_percent,
        manual_share_percent: manualShares[obj.id],
      }));

      if (!hasCollectibleMixedItems(effectiveObjects)) {
        toast.error('Không có phế liệu thuộc danh mục thu gom để tạo đơn.');
        return;
      }

      const mixedPricing = calculateMixedPilePricingRecommendation({
        detectedObjects: effectiveObjects,
        totalWeightKg: Number(estimatedWeight) || 20,
        nearestDepot: pricingDepot,
        qualityId: qualityCondition,
        fulfillment: fulfillmentMethod,
        userLocation,
      });

      const logicalDescription = buildLogicalOrderDescription({
        mode: 'mixed_pile',
        detectedObjects: mixedPricing.items,
        qualityCondition,
        fulfillmentMethod,
      });

      navigate('/seller/create', {
        state: {
          aiResult: {
            ...aiResult,
            scan_mode: 'mixed_pile',
            primary_class: 'mixed_pile',
            name_vi: 'Đống phế liệu hỗn hợp đa vật thể',
            confidence: aiResult.confidence,
            icon: 'layers',
            price_range: `${mixedPricing.averageUnitPrice.toLocaleString('vi-VN')} đ/kg (Trung bình)`,
            unit: 'kg',
            suggested_description: logicalDescription,
            is_recyclable: true,
            material_type: 'MIXED',
            imagePreview: selectedImage?.preview,
            imageFile: selectedImage?.file,
            address: userLocation.address,
            latitude: userLocation.lat,
            longitude: userLocation.lng,
            targetDepotId: chosenDepot?.id || null,
            selectedDepot: chosenDepot || null,
            nearestDepotName: pricingDepot?.name || null,
            estimatedWeight: Number(estimatedWeight) || 20,
            recommendedPricePerKg: mixedPricing.averageUnitPrice,
            estimatedTotalPayout: mixedPricing.totalEstimatedValue,
            qualityCondition,
            fulfillmentMethod,
            detected_objects: mixedPricing.items,
            mixed_summary: aiResult.mixed_summary,
            focusSchedule,
          },
        },
      });
      return;
    }

    // Chế độ 1: Quét 1 vật thể đơn lẻ (Single Item)
    const predictions = normalizeAiPredictions(aiResult);
    const itemToUse = targetItem || predictions[selectedPredictionIndex] || predictions[0];
    if (!itemToUse) return;
    if (!isCollectibleWasteItem(itemToUse)) {
      toast.error(`Loại rác "${itemToUse.name_vi}" không thuộc danh mục thu gom nên không thể tạo đơn.`);
      return;
    }

    const calcPrice = (!overrideDepot && customPrice) || calculateSmartPriceRecommendation({
      wasteItem: itemToUse,
      nearestDepot: pricingDepot,
      weightKg: Number(estimatedWeight) || 1,
      qualityId: qualityCondition,
      fulfillment: fulfillmentMethod,
      userLocation,
    });

    const logicalDescription = buildLogicalOrderDescription({
      mode: 'single',
      wasteItem: itemToUse,
      qualityCondition,
      fulfillmentMethod,
    });

    navigate('/seller/create', {
      state: {
        aiResult: {
          ...aiResult,
          scan_mode: 'single',
          primary_class: itemToUse.class_key,
          name_vi: itemToUse.name_vi,
          confidence: itemToUse.confidence,
          icon: itemToUse.icon,
          price_range: itemToUse.price_range,
          unit: itemToUse.unit,
          recycling_tip: itemToUse.recycling_tip,
          suggested_description: logicalDescription,
          is_recyclable: itemToUse.is_recyclable,
          material_type: itemToUse.material_type,
          selectedRank: itemToUse.rank,
          top_predictions: predictions,
          imagePreview: selectedImage?.preview,
          imageFile: selectedImage?.file,

          // Các trường thị trường thông minh truyền sang CreateRequest
          address: userLocation.address,
          latitude: userLocation.lat,
          longitude: userLocation.lng,
          targetDepotId: chosenDepot?.id || null,
          selectedDepot: chosenDepot || null,
          nearestDepotName: pricingDepot?.name || null,
          estimatedWeight: Number(estimatedWeight) || 10,
          recommendedPricePerKg: calcPrice.recommendedUnitPrice,
          estimatedTotalPayout: calcPrice.estimatedTotal,
          qualityCondition,
          fulfillmentMethod,
          priceSource: calcPrice.priceSource,
          breakdown: calcPrice.breakdown,
          focusSchedule,
        },
      },
    });
  };

  // Helper render bộ chọn kho vựa tùy chọn ngay trong phần AI Recommendation
  const renderOptionalDepotSelector = (referenceWasteItem = null, canCreateOrder = true) => {
    const isOrderAllowed =
      canCreateOrder && (referenceWasteItem ? isCollectibleWasteItem(referenceWasteItem) : true);
    if (!depotsList || depotsList.length === 0) {
      return (
        <p className="text-xs text-d-on-surface-variant italic">
          * Nhập địa chỉ thu gom cụ thể để hệ thống gợi ý các kho vựa gần nhất và tính cự ly di chuyển.
        </p>
      );
    }

    const chosenDepot = depotsList.find((d) => d.id === selectedDepotId) || null;
    const visibleDepots = showAllDepots ? depotsList : depotsList.slice(0, 3);

    return (
      <div className="pt-2 space-y-2">
        <div className="flex items-center justify-between gap-2 flex-wrap">
          <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
            <Store size={14} className="text-d-primary" />
            <span>Chọn kho vựa tạo đơn luôn (Tùy chọn):</span>
          </label>
          <span className="text-[11px] font-semibold px-2 py-0.5 rounded-full bg-d-surface-container text-d-on-surface-variant">
            {chosenDepot ? `Đã chọn: ${chosenDepot.name}` : 'Không bắt buộc'}
          </span>
        </div>

        <div className="space-y-1.5">
          {/* Lựa chọn 0: Không chọn cố định trước */}
          <div
            onClick={() => setSelectedDepotId(null)}
            className={`p-2.5 rounded-xl border transition-all cursor-pointer flex items-center justify-between gap-2 text-sm ${
              !chosenDepot
                ? 'border-2 border-d-primary bg-d-primary/5 shadow-2xs'
                : 'border-d-border-subtle bg-d-surface hover:bg-d-surface-container'
            }`}
          >
            <div className="flex items-center gap-2.5 min-w-0">
              <div className="shrink-0">
                {!chosenDepot ? (
                  <div className="w-4 h-4 rounded-full bg-d-primary text-d-on-primary flex items-center justify-center">
                    <Check size={10} strokeWidth={3} />
                  </div>
                ) : (
                  <div className="w-4 h-4 rounded-full border border-d-border-subtle" />
                )}
              </div>
              <div className="min-w-0">
                <span className="font-bold text-d-on-surface block">
                  Chưa chọn kho cố định (Chọn sau hoặc Nổ đơn tự do)
                </span>
                {nearestDepot && (
                  <span className="text-xs text-d-on-surface-variant block truncate">
                    Đang tham chiếu giá từ kho gần nhất: {nearestDepot.name}
                  </span>
                )}
              </div>
            </div>
          </div>

          {/* Danh sách kho vựa để chọn luôn nếu thích */}
          {visibleDepots.map((depot) => {
            const isChosen = selectedDepotId === depot.id;
            const isNearest = nearestDepot?.id === depot.id;
            const publishedPrice = referenceWasteItem ? getDepotPublishedPrice(depot, referenceWasteItem) : null;
            const distKm = depot.routingDistanceKm ?? depot.distanceKm ?? null;

            return (
              <div
                key={depot.id}
                onClick={() => setSelectedDepotId(isChosen ? null : depot.id)}
                className={`p-3 rounded-xl border transition-all cursor-pointer flex items-center justify-between gap-2.5 text-sm ${
                  isChosen
                    ? 'border-2 border-emerald-600 bg-emerald-500/10 shadow-xs'
                    : 'border-d-border-subtle bg-d-surface hover:border-d-primary/40 hover:bg-d-surface-container'
                }`}
              >
                <div className="flex items-start gap-2.5 min-w-0 flex-1">
                  <div className="shrink-0 mt-0.5">
                    {isChosen ? (
                      <div className="w-4 h-4 rounded-full bg-emerald-600 text-white flex items-center justify-center">
                        <Check size={10} strokeWidth={3} />
                      </div>
                    ) : (
                      <div className="w-4 h-4 rounded-full border border-d-border-subtle" />
                    )}
                  </div>

                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-1.5 flex-wrap">
                      <span className="font-bold text-d-on-surface break-words">
                        {depot.name}
                      </span>
                      {isNearest && (
                        <span className="text-[11px] font-bold px-1.5 py-0.5 rounded bg-emerald-600/15 text-emerald-700 dark:text-emerald-300 shrink-0">
                          📍 Gần nhất
                        </span>
                      )}
                      {publishedPrice && (
                        <span className="text-[11px] font-bold px-1.5 py-0.5 rounded bg-amber-500/15 text-amber-800 dark:text-amber-300 shrink-0">
                          Giá niêm yết: {publishedPrice.toLocaleString('vi-VN')} đ/kg
                        </span>
                      )}
                    </div>
                    <p className="text-xs text-d-on-surface-variant truncate mt-0.5">
                      {depot.address}
                    </p>
                    <div className="flex items-center gap-2 mt-1 text-[11px] text-d-on-surface-variant flex-wrap">
                      <span className="font-bold text-amber-700 dark:text-amber-400">
                        ★ {depot.avgRating?.toFixed(1) || '5.0'}
                      </span>
                      <span>• {depot.totalDone || 0} đơn</span>
                      {distKm != null && (
                        <span className="font-semibold text-emerald-700 dark:text-emerald-400">
                          • {distKm.toFixed(1)} km{depot.routingDurationText ? ` (${depot.routingDurationText})` : ''}
                        </span>
                      )}
                    </div>
                  </div>
                </div>

                <button
                  type="button"
                  disabled={!isOrderAllowed}
                  onClick={(e) => {
                    e.stopPropagation();
                    if (!isOrderAllowed) return;
                    setSelectedDepotId(depot.id);
                    handleProceedToCreateRequest(referenceWasteItem, null, depot);
                  }}
                  className={`px-3 py-1.5 rounded-full text-xs font-bold transition-all shrink-0 ${
                    !isOrderAllowed
                      ? 'bg-d-surface-container text-d-on-surface-variant opacity-50 cursor-not-allowed'
                      : isChosen
                        ? 'bg-emerald-600 text-white hover:bg-emerald-700 shadow-2xs cursor-pointer'
                        : 'bg-d-surface-container text-d-on-surface hover:bg-d-primary hover:text-d-on-primary cursor-pointer'
                  }`}
                >
                  {isOrderAllowed ? 'Tạo đơn kho này' : 'Không thu gom'}
                </button>
              </div>
            );
          })}
        </div>

        {depotsList.length > 3 && (
          <button
            type="button"
            onClick={() => setShowAllDepots((prev) => !prev)}
            className="text-xs font-bold text-d-primary hover:underline flex items-center gap-1 cursor-pointer"
          >
            <span>
              {showAllDepots
                ? 'Thu gọn danh sách kho'
                : `Xem thêm ${depotsList.length - 3} kho vựa khác`}
            </span>
            {showAllDepots ? <ChevronUp size={13} /> : <ChevronDown size={13} />}
          </button>
        )}
      </div>
    );
  };

  const hasResultView = Boolean(aiResult) || isScanning;

  return (
    <div className="flex flex-col p-4 md:p-6 gap-6 w-full max-w-7xl mx-auto">
      {/* Hidden Canvas for Camera Snapshots */}
      <canvas ref={canvasRef} className="hidden" />

      {/* Header & Status */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <div className="inline-flex items-center gap-2 px-3 py-1 rounded-full bg-d-primary-container text-d-on-primary-container text-xs font-bold mb-2">
            <Sparkles size={14} className="animate-spin-slow" />
            <span>Thị giác máy tính AI (Computer Vision)</span>
          </div>
          <h1 className="font-d-headline-lg text-d-headline-lg text-d-on-surface">
            Trợ lý AI Phân loại Phế liệu & Định giá
          </h1>
          <p className="font-d-body-md text-d-body-md text-d-on-surface-variant mt-1">
            {scanMode === 'mixed_pile'
              ? 'Nhận diện đống phế liệu hỗn hợp, vẽ nhiều bounding box riêng biệt và ước lượng cơ cấu % thành phần theo tỷ trọng vật lý.'
              : 'Chụp ảnh phế liệu để mô hình EfficientNet-B4 + YOLOv8 tự động nhận diện 12 loại rác, kiểm tra khả năng tái chế và định giá thị trường.'}
          </p>
        </div>

        {/* Action Controls: Mode Switcher & AI Service Health Badge */}
        <div className="flex flex-col sm:flex-row sm:items-center gap-3 shrink-0">
          {/* Mode Switcher: Single Item vs Mixed Pile */}
          <div className="flex items-center gap-1.5 p-1 bg-d-surface-container-low rounded-2xl border border-d-border-subtle shrink-0">
            <button
              type="button"
              id="btn-mode-single"
              onClick={() => {
                updateScanMode('single');
                if (selectedImage) {
                  runScan(selectedImage.file, selectedImage.base64, 'single');
                }
              }}
              className={`px-3 py-1.5 rounded-xl text-xs font-bold transition-all flex items-center justify-center gap-1.5 cursor-pointer ${
                scanMode === 'single'
                  ? 'bg-d-primary text-d-on-primary shadow-xs'
                  : 'text-d-on-surface-variant hover:text-d-on-surface hover:bg-d-surface-container'
              }`}
            >
              <MaterialIcon name="crop_free" className="text-sm" />
              <span>Vật thể đơn lẻ</span>
            </button>
            <button
              type="button"
              id="btn-mode-mixed"
              onClick={() => {
                updateScanMode('mixed_pile');
                if (selectedImage) {
                  runScan(selectedImage.file, selectedImage.base64, 'mixed_pile');
                }
              }}
              className={`px-3 py-1.5 rounded-xl text-xs font-bold transition-all flex items-center justify-center gap-1.5 cursor-pointer ${
                scanMode === 'mixed_pile'
                  ? 'bg-amber-600 text-white shadow-xs'
                  : 'text-d-on-surface-variant hover:text-d-on-surface hover:bg-d-surface-container'
              }`}
            >
              <Layers size={14} />
              <span>Đống phế liệu hỗn hợp</span>
            </button>
          </div>

          {/* AI Service Health Badge */}
          <div>
            {aiStatus?.status === 'healthy' || aiStatus?.status === 'ok' ? (
              <div className="inline-flex items-center gap-2 px-3 py-1.5 rounded-xl bg-emerald-500/10 text-emerald-600 border border-emerald-500/20 text-xs font-semibold">
                <span className="w-2 h-2 rounded-full bg-emerald-500 animate-pulse" />
                <span>AI Service ({aiStatus.device || 'CUDA/CPU'})</span>
              </div>
            ) : (
              <div className="inline-flex items-center gap-2 px-3 py-1.5 rounded-xl bg-amber-500/10 text-amber-600 border border-amber-500/20 text-xs font-semibold">
                <span className="w-2 h-2 rounded-full bg-amber-500" />
                <span>{import.meta.env.DEV ? 'Máy chủ AI: Port 5005 (chưa kết nối)' : 'Dịch vụ AI chưa sẵn sàng'}</span>
              </div>
            )}
          </div>
        </div>
      </div>

      {/* Main Scan Panel */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
        {/* Left Column: Camera / Upload / Image Preview (7 cols) */}
        <div className={`space-y-4 ${hasResultView ? "lg:col-span-5 lg:sticky lg:top-4" : "lg:col-span-7"}`}>
          {/* Mode Switcher Tabs */}
          <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl p-1.5 flex gap-1 shadow-xs">
            <button
              type="button"
              onClick={() => {
                setActiveTab('upload');
                stopCamera();
              }}
              className={`flex-1 py-2.5 px-4 rounded-xl text-xs font-bold transition-all flex items-center justify-center gap-2 ${
                activeTab === 'upload'
                  ? 'bg-d-primary text-d-on-primary shadow-sm'
                  : 'text-d-on-surface-variant hover:text-d-on-surface hover:bg-d-surface-container-low'
              }`}
            >
              <Upload size={16} />
              <span>Tải ảnh từ máy</span>
            </button>
            <button
              type="button"
              onClick={() => {
                setActiveTab('camera');
                setSelectedImage(null);
                setAiResult(null);
              }}
              className={`flex-1 py-2.5 px-4 rounded-xl text-xs font-bold transition-all flex items-center justify-center gap-2 ${
                activeTab === 'camera'
                  ? 'bg-d-primary text-d-on-primary shadow-sm'
                  : 'text-d-on-surface-variant hover:text-d-on-surface hover:bg-d-surface-container-low'
              }`}
            >
              <Camera size={16} />
              <span>Quét Camera Trực tiếp</span>
            </button>
          </div>

          {/* Quick Demo Sample Test Chips */}
          <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl p-3.5 shadow-xs flex flex-wrap items-center justify-between gap-2.5">
            <span className="text-xs font-bold text-d-on-surface flex items-center gap-1.5">
              <Sparkles size={14} className="text-d-primary" />
              <span>Thử nhanh với mẫu AI:</span>
            </span>
            <div className="flex flex-wrap gap-2">
              {DEMO_SAMPLES.map((sample) => (
                <button
                  key={sample.id}
                  id={`btn-sample-${sample.id}`}
                  type="button"
                  disabled={isScanning}
                  onClick={() => handleSelectSample(sample)}
                  className={`px-3 py-1.5 rounded-xl border text-xs font-bold flex items-center gap-1.5 transition-all cursor-pointer disabled:opacity-50 shadow-2xs ${
                    sample.mode === 'mixed_pile'
                      ? 'border-amber-500/40 bg-amber-500/10 hover:bg-amber-500/20 text-amber-800 dark:text-amber-300'
                      : 'border-d-primary/40 bg-d-primary/5 hover:bg-d-primary/15 text-d-primary'
                  }`}
                >
                  <MaterialIcon name={sample.icon || 'category'} className="text-sm" />
                  <span>{sample.title}</span>
                </button>
              ))}
            </div>
          </div>

          {/* Viewport Box */}
          <div
            className={`relative bg-zinc-950 rounded-3xl overflow-hidden border border-d-border-subtle shadow-md flex items-center justify-center ${
              selectedImage ? 'min-h-[280px] p-2' : 'aspect-4/3'
            }`}
          >
            {/* View 1: Live Video Camera */}
            {activeTab === 'camera' && !selectedImage && (
              <div className="relative w-full h-full flex items-center justify-center bg-black">
                <video
                  ref={videoRef}
                  autoPlay
                  playsInline
                  muted
                  className="w-full h-full object-cover"
                />

                {/* Target Frame / Reticle */}
                <div className="absolute inset-8 border-2 border-dashed border-white/60 rounded-2xl pointer-events-none flex flex-col justify-between p-4">
                  <div className="flex justify-between items-center text-[11px] font-mono font-bold text-white/80 bg-black/40 px-2 py-1 rounded backdrop-blur-xs w-fit">
                    <span>{scanMode === 'mixed_pile' ? 'HƯỚNG CAMERA VÀO ĐỐNG PHẾ LIỆU HỖN HỢP' : 'HƯỚNG CAMERA VÀO VẬT THỂ PHẾ LIỆU'}</span>
                  </div>
                  <div className="text-center text-xs text-white/90 bg-black/50 py-1.5 px-3 rounded-full backdrop-blur-xs self-center">
                    {scanMode === 'mixed_pile'
                      ? 'Lấy toàn cảnh đống phế liệu để AI phát hiện nhiều vật thể'
                      : 'Đặt vật thể vào giữa khung để AI nhận diện chuẩn nhất'}
                  </div>
                </div>

                {cameraLoading && (
                  <div className="absolute inset-0 bg-black/80 flex flex-col items-center justify-center gap-3 text-white">
                    <Loader2 size={32} className="animate-spin text-d-primary" />
                    <span className="text-sm font-semibold">Đang kích hoạt Camera...</span>
                  </div>
                )}

                {/* Camera Shutter Button */}
                {cameraActive && (
                  <div className="absolute bottom-5 inset-x-0 flex justify-center items-center gap-4">
                    <button
                      type="button"
                      onClick={capturePhoto}
                      className="w-16 h-16 rounded-full bg-white border-4 border-d-primary shadow-lg flex items-center justify-center active:scale-90 transition-transform cursor-pointer"
                      title="Chụp ảnh để AI phân tích"
                    >
                      <div className="w-12 h-12 rounded-full bg-d-primary flex items-center justify-center text-white">
                        <Camera size={22} />
                      </div>
                    </button>
                  </div>
                )}
              </div>
            )}

            {/* View 2: Upload Zone */}
            {activeTab === 'upload' && !selectedImage && (
              <div
                onClick={() => fileInputRef.current?.click()}
                onDragOver={(e) => {
                  e.preventDefault();
                  e.stopPropagation();
                }}
                onDrop={(e) => {
                  e.preventDefault();
                  e.stopPropagation();
                  const droppedFile = e.dataTransfer?.files?.[0];
                  if (droppedFile) processSelectedFile(droppedFile);
                }}
                className="w-full h-full flex flex-col items-center justify-center p-6 text-center cursor-pointer bg-d-surface-container-low hover:bg-d-surface-container transition-colors group"
              >
                <div className="w-16 h-16 rounded-2xl bg-d-surface-container text-d-primary flex items-center justify-center mb-3 group-hover:scale-110 transition-transform">
                  <Upload size={28} />
                </div>
                <h3 className="font-bold text-d-on-surface text-base">
                  {scanMode === 'mixed_pile' ? 'Tải hoặc kéo thả ảnh đống phế liệu hỗn hợp' : 'Chọn hoặc kéo thả ảnh phế liệu vào đây'}
                </h3>
                <p className="text-xs text-d-on-surface-variant mt-1 max-w-sm">
                  {scanMode === 'mixed_pile'
                    ? 'Chụp góc rộng bao quát toàn bộ đống phế liệu (JPG, PNG, WebP) để AI trích xuất nhiều vật thể.'
                    : 'Hỗ trợ định dạng JPG, PNG, WebP (Tối đa 15MB). Bạn có thể chụp ảnh thùng carton, chai lọ, vỏ lon, giấy báo...'}
                </p>
                <button
                  type="button"
                  className="mt-4 px-5 py-2 rounded-full bg-d-primary text-d-on-primary text-xs font-bold shadow-xs hover:bg-[#385500] transition-colors"
                >
                  Chọn tệp từ máy
                </button>
              </div>
            )}

            {/* View 3: Image Preview with AI Bounding Boxes (Single & Mixed Pile) */}
            {selectedImage && (
              <div className="relative w-full flex items-center justify-center bg-zinc-950 select-none">
                <div className="relative inline-block max-w-full">
                  <img
                    src={scanMode === 'mixed_pile' ? selectedImage.preview : (aiResult?.annotated_image || selectedImage.preview)}
                    alt="Scanned waste"
                    className="block max-w-full max-h-[500px] w-auto h-auto rounded-2xl"
                  />

                  {/* ── Interactive Bounding Boxes Overlay (khớp chính xác 100% khung ảnh thật) ── */}
                  {aiResult && !isScanning && (
                    <div className="absolute inset-0 pointer-events-none">
                      {/* Chế độ Mixed Pile: Nhiều bounding box đa màu sắc */}
                      {scanMode === 'mixed_pile' && aiResult.detected_objects?.length > 0 ? (
                        aiResult.detected_objects
                          .filter((obj) => !hiddenBoxIds.has(obj.id))
                          .map((obj, i) => {
                            const box = obj.bounding_box || {};
                            const imgW = box.image_width || 640;
                            const imgH = box.image_height || 480;
                            const x1 = Math.max(0, Math.min(100, (box.x1 / imgW) * 100));
                            const y1 = Math.max(0, Math.min(100, (box.y1 / imgH) * 100));
                            const width = Math.max(3, Math.min(100 - x1, (box.width / imgW) * 100));
                            const height = Math.max(3, Math.min(100 - y1, (box.height / imgH) * 100));
                            const isHovered = hoveredBoxId === obj.id;
                            const color = obj.color || '#10b981';
                            const placeInsideTop = y1 < 9;
                            const alignRight = x1 > 52;
                            const shortLabel = SHORT_BOX_LABELS[obj.class_key] || stripVietnameseAccents(obj.name_vi);

                            return (
                              <div
                                key={obj.id || i}
                                onMouseEnter={() => setHoveredBoxId(obj.id)}
                                onMouseLeave={() => setHoveredBoxId(null)}
                                className={`absolute pointer-events-auto transition-all duration-150 cursor-pointer rounded-lg ${
                                  isHovered ? 'ring-4 ring-white shadow-2xl scale-[1.01] z-30' : 'z-20'
                                }`}
                                style={{
                                  left: `${x1}%`,
                                  top: `${y1}%`,
                                  width: `${width}%`,
                                  height: `${height}%`,
                                  border: `2.5px solid ${color}`,
                                  backgroundColor: `${color}18`,
                                }}
                              >
                                {/* Label Tag on Bounding Box (không dấu, gọn gàng không tràn mép ảnh) */}
                                <div
                                  className={`absolute ${
                                    placeInsideTop ? 'top-1' : '-top-6'
                                  } ${
                                    alignRight ? 'right-0' : 'left-0'
                                  } px-2 py-0.5 rounded-md text-[10px] font-bold text-white shadow-md flex items-center gap-1 whitespace-nowrap`}
                                  style={{ backgroundColor: color }}
                                >
                                  <span>{shortLabel}</span>
                                  <span className="opacity-95 font-mono font-normal">
                                    ({obj.confidence}%)
                                  </span>
                                </div>
                              </div>
                            );
                          })
                      ) : !aiResult.annotated_image && aiResult.bounding_box ? (
                        /* Chế độ Single Item dự phòng khi không có annotated_image từ server */
                        (() => {
                          const box = aiResult.bounding_box;
                          const imgW = box.image_width || 640;
                          const imgH = box.image_height || 480;
                          const x1 = Math.max(0, Math.min(100, (box.x1 / imgW) * 100));
                          const y1 = Math.max(0, Math.min(100, (box.y1 / imgH) * 100));
                          const width = Math.max(3, Math.min(100 - x1, (box.width / imgW) * 100));
                          const height = Math.max(3, Math.min(100 - y1, (box.height / imgH) * 100));
                          const placeInsideTop = y1 < 9;

                          return (
                            <div
                              className="absolute pointer-events-none rounded-lg border-2 border-emerald-500 bg-emerald-500/10 z-20"
                              style={{
                                left: `${x1}%`,
                                top: `${y1}%`,
                                width: `${width}%`,
                                height: `${height}%`,
                              }}
                            >
                              <div
                                className={`absolute ${
                                  placeInsideTop ? 'top-1 left-1' : '-top-6 left-0'
                                } px-2 py-0.5 rounded-md text-[10px] font-bold text-white bg-emerald-600 shadow-md whitespace-nowrap`}
                              >
                                {stripVietnameseAccents(aiResult.name_vi)} ({aiResult.confidence}%)
                              </div>
                            </div>
                          );
                        })()
                      ) : null}
                    </div>
                  )}
                </div>

                {/* Scanning Laser Animation */}
                {isScanning && (
                  <div className="absolute inset-0 bg-black/40 backdrop-blur-xs flex flex-col items-center justify-center p-6 text-white text-center">
                    {/* Animated laser line */}
                    <div className="absolute inset-x-0 h-1 bg-gradient-to-r from-transparent via-emerald-400 to-transparent shadow-[0_0_15px_#10b981] animate-bounce" />
                    <Loader2 size={36} className="animate-spin text-emerald-400 mb-3" />
                    <p className="font-bold text-base tracking-wide">
                      {scanMode === 'mixed_pile'
                        ? 'Đang phân tích đống phế liệu hỗn hợp đa vật thể...'
                        : 'Mô hình AI đang phân tích phế liệu...'}
                    </p>
                    <p className="text-xs text-zinc-300 mt-1 max-w-xs">
                      {scanMode === 'mixed_pile'
                        ? 'YOLOv8 đang định vị nhiều bounding box và ước tính cơ cấu % theo tỷ trọng vật lý...'
                        : 'Đang chạy YOLOv8 định vị đối tượng, trích xuất OCR văn bản và xếp loại EfficientNet-B4...'}
                    </p>
                  </div>
                )}
              </div>
            )}
          </div>

          {/* Action Bar under Viewport */}
          <div className="flex items-center justify-between gap-3">
            <input
              ref={fileInputRef}
              type="file"
              accept="image/*"
              onChange={handleFileSelect}
              className="hidden"
            />

            {selectedImage ? (
              <button
                type="button"
                onClick={resetScanner}
                className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-9 px-4 py-1.5 text-[13px] border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container"
              >
                <RefreshCw size={14} />
                <span>Quét ảnh khác</span>
              </button>
            ) : (
              <span className="text-xs text-d-on-surface-variant">
                Gợi ý: {scanMode === 'mixed_pile' ? 'Chụp góc rộng bao quát đống phế liệu' : 'Chụp ở nơi đủ sáng để đạt độ chính xác tối đa'}.
              </span>
            )}

            {selectedImage && !isScanning && !aiResult && (
              <button
                type="button"
                onClick={() => runScan(selectedImage.file, selectedImage.base64, scanMode)}
                className="inline-flex items-center gap-2 px-5 py-2.5 rounded-full bg-d-primary text-d-on-primary text-xs font-bold hover:bg-[#385500] transition-colors cursor-pointer"
              >
                <Sparkles size={14} />
                <span>Phân tích lại ({scanMode === 'mixed_pile' ? 'Đa vật thể' : 'Đơn vật thể'})</span>
              </button>
            )}
          </div>
        </div>

        {/* Right Column: AI Analysis Results Card (5 cols) */}
        <div className={`space-y-4 ${hasResultView ? "lg:col-span-7" : "lg:col-span-5"}`}>
          {!aiResult && !isScanning && (
            <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-3xl p-6 text-center space-y-4 shadow-sm">
              <div className="w-14 h-14 rounded-2xl bg-d-primary-container text-d-on-primary-container flex items-center justify-center mx-auto">
                <MaterialIcon name="smart_toy" className="text-3xl text-d-primary" />
              </div>
              <div>
                <h3 className="font-bold text-d-on-surface text-base">
                  Sẵn sàng nhận diện phế liệu
                </h3>
                <p className="text-sm text-d-on-surface-variant mt-1.5 leading-relaxed">
                  {scanMode === 'mixed_pile'
                    ? 'Chế độ Đống hỗn hợp giúp bạn chụp toàn bộ đống phế liệu, AI sẽ tự động tách từng loại (nhiều bounding box), tính % khối lượng và tổng tiền.'
                    : 'Chụp ảnh hoặc chọn ảnh phế liệu của bạn. Trí tuệ nhân tạo sẽ tự động nhận biết loại vật liệu, giá bán tham khảo và tư vấn cách phân loại tối ưu.'}
                </p>
              </div>

              {/* Supported Materials Tags */}
              <div className="pt-2 border-t border-d-border-subtle">
                <p className="text-xs font-bold text-d-on-surface-variant uppercase tracking-wider mb-2.5">
                  12 Nhóm phế liệu AI hỗ trợ:
                </p>
                <div className="flex flex-wrap gap-1.5 justify-center">
                  {[
                    'Bìa Carton', 'Giấy vụn', 'Chai nhựa PET', 'Vỏ lon nhôm',
                    'Sắt phế liệu', 'Chai thủy tinh', 'Pin cũ', 'Vải vụn',
                  ].map((cat) => (
                    <span
                      key={cat}
                      className="text-xs px-2.5 py-1 rounded-lg bg-d-surface-container text-d-on-surface font-medium"
                    >
                      {cat}
                    </span>
                  ))}
                </div>
              </div>
            </div>
          )}

          {/* AI Result Card: MIXED PILE MODE (Đa bounding box & cơ cấu tỷ trọng vật lý) */}
          {aiResult && scanMode === 'mixed_pile' && (() => {
            const detectedObjects = (aiResult.detected_objects || []).map((obj) => ({
              ...obj,
              estimated_share_percent: manualShares[obj.id] ?? obj.estimated_share_percent,
              manual_share_percent: manualShares[obj.id],
            }));
            const chosenDepot = depotsList.find((d) => d.id === selectedDepotId) || null;
            const pricingDepot = chosenDepot || nearestDepot;
            const mixedPricing = calculateMixedPilePricingRecommendation({
              detectedObjects,
              totalWeightKg: Number(estimatedWeight) || 20,
              nearestDepot: pricingDepot,
              qualityId: qualityCondition,
              fulfillment: fulfillmentMethod,
              userLocation,
            });

            const hasManualAdjustments = Object.keys(manualShares).length > 0;
            const canCreateMixedOrder = hasCollectibleMixedItems(detectedObjects);

            return (
              <div className="bg-d-surface-container-lowest border border-amber-500/30 rounded-3xl p-6 shadow-md space-y-6">
                {/* Header Banner: Mixed Pile Overview */}
                <div className="flex items-start justify-between gap-3 pb-4 border-b border-d-border-subtle">
                  <div className="flex items-start gap-3">
                    <div className="w-12 h-12 rounded-2xl bg-amber-500/20 text-amber-700 dark:text-amber-300 flex items-center justify-center shrink-0 shadow-sm border border-amber-500/30">
                      <Layers size={24} />
                    </div>
                    <div>
                      <div className="flex items-center gap-2 flex-wrap">
                        <h3 className="font-bold text-d-on-surface text-lg">
                          Đống phế liệu hỗn hợp
                        </h3>
                        <span className="inline-flex items-center gap-1 text-xs font-bold px-2 py-0.5 rounded-full bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                          📦 {detectedObjects.length} Vật thể phát hiện
                        </span>
                      </div>
                      <p className="text-sm text-d-on-surface-variant mt-0.5">
                        {aiResult.mixed_summary || 'Phát hiện nhiều loại phế liệu khác nhau trong một khung hình.'}
                      </p>
                    </div>
                  </div>
                </div>

                {/* ── Thông tin Khoa học Vật lý: Chuẩn hóa Trọng số Tỷ trọng Rời (Bulk Density) ── */}
                <div className="p-3.5 rounded-2xl bg-amber-500/10 border border-amber-500/20 text-sm space-y-1.5">
                  <div className="flex items-center justify-between">
                    <span className="font-bold text-amber-800 dark:text-amber-300 flex items-center gap-1.5 text-sm">
                      <Sparkles size={14} className="text-amber-600" />
                      <span>Chuẩn hóa Trọng số Tỷ trọng Vật lý (Bulk Density Index):</span>
                    </span>
                    {hasManualAdjustments && (
                      <button
                        type="button"
                        onClick={handleResetManualShares}
                        className="text-xs font-bold text-d-primary hover:underline flex items-center gap-1 cursor-pointer"
                      >
                        <RotateCcw size={12} />
                        <span>Hoàn tác tỷ lệ AI</span>
                      </button>
                    )}
                  </div>
                  <p className="text-xs text-d-on-surface-variant leading-relaxed">
                    Hệ thống tự động quy đổi diện tích quang học 2D sang khối lượng thực tế (kg) bằng công thức: <code className="font-mono text-d-on-surface bg-d-surface-container px-1 py-0.5 rounded">M = Area × ρ × Conf</code>.
                    Chai nhựa rỗng nhẹ được chiết giảm thể tích (ρ = 0.45), kim loại nặng được tăng trọng số cân ký (ρ = 3.8). Bạn có thể kéo thanh trượt bên dưới để tinh chỉnh theo ý muốn.
                  </p>
                </div>

                {/* ── Visual Stacked Composition Bar ── */}
                <div className="space-y-1.5">
                  <div className="flex justify-between text-sm font-bold text-d-on-surface">
                    <span>Cơ cấu khối lượng phế liệu thực tế (Cân ký):</span>
                    <span className="font-mono text-emerald-600 font-bold">100% khối lượng (~{estimatedWeight} kg)</span>
                  </div>
                  <div className="w-full h-4 bg-d-surface-container rounded-full overflow-hidden flex shadow-inner">
                    {detectedObjects.map((obj) => (
                      <div
                        key={obj.id}
                        className="h-full transition-all duration-300 relative group cursor-pointer"
                        style={{
                          width: `${obj.estimated_share_percent}%`,
                          backgroundColor: obj.color,
                        }}
                        onMouseEnter={() => setHoveredBoxId(obj.id)}
                        onMouseLeave={() => setHoveredBoxId(null)}
                        title={`${obj.name_vi}: ${obj.estimated_share_percent}% khối lượng (Diện tích ảnh: ${obj.visual_area_percent || '~'}%)`}
                      />
                    ))}
                  </div>
                </div>

                {/* ── Detected Objects Component Cards List with Interactive Sliders ── */}
                <div className="space-y-2.5">
                  <div className="flex items-center justify-between text-sm font-bold text-d-on-surface">
                    <span>Phân bổ chi tiết & Tinh chỉnh tỷ lệ (Slider):</span>
                    <span className="text-xs text-d-on-surface-variant font-normal">
                      Kéo trượt để thay đổi %
                    </span>
                  </div>

                  <div className="space-y-2.5 max-h-80 overflow-y-auto pr-1">
                    {mixedPricing.items.map((item) => {
                      const isHovered = hoveredBoxId === item.id;
                      const isHidden = hiddenBoxIds.has(item.id);

                      return (
                        <div
                          key={item.id}
                          onMouseEnter={() => setHoveredBoxId(item.id)}
                          onMouseLeave={() => setHoveredBoxId(null)}
                          className={`p-3.5 rounded-2xl border transition-all space-y-2.5 ${
                            isHovered
                              ? 'border-2 shadow-xs ring-2 scale-[1.005]'
                              : 'border-d-border-subtle bg-d-surface-container-low hover:bg-d-surface-container'
                          }`}
                          style={{
                            borderColor: isHovered ? item.color : undefined,
                            backgroundColor: isHovered ? `${item.color}08` : undefined,
                          }}
                        >
                          <div className="flex items-center justify-between gap-3">
                            <div className="flex items-center gap-2.5 min-w-0">
                              {/* Color Dot & Visibility Toggle */}
                              <button
                                type="button"
                                onClick={(e) => {
                                  e.stopPropagation();
                                  toggleBoxVisibility(item.id);
                                }}
                                className="w-6 h-6 rounded-lg flex items-center justify-center transition-colors cursor-pointer shrink-0"
                                title={isHidden ? 'Hiện Bounding Box' : 'Ẩn Bounding Box'}
                                style={{ backgroundColor: `${item.color}20`, color: item.color }}
                              >
                                {isHidden ? <EyeOff size={14} /> : <Eye size={14} />}
                              </button>

                              <div className="min-w-0">
                                <div className="flex items-center gap-1.5 flex-wrap">
                                  <span className="font-bold text-sm text-d-on-surface truncate">
                                    {item.name_vi}
                                  </span>
                                  <span
                                    className="text-[11px] font-bold px-1.5 py-0.2 rounded font-mono text-white"
                                    style={{ backgroundColor: item.color }}
                                  >
                                    {item.estimated_share_percent}% khối lượng
                                  </span>
                                  {item.bulk_density && (
                                    <span className="text-[11px] font-mono px-1.5 py-0.2 rounded bg-d-surface-container text-d-on-surface-variant">
                                      ρ={item.bulk_density}
                                    </span>
                                  )}
                                </div>
                                <p className="text-xs text-d-on-surface-variant truncate mt-0.5">
                                  Khối lượng: <strong className="text-d-on-surface font-mono">~{item.itemWeightKg} kg</strong> · Đơn giá: {item.unitPrice.toLocaleString('vi-VN')} đ/kg
                                  {item.visual_area_percent != null && (
                                    <span className="opacity-75 font-mono ml-1.5">
                                      (Diện tích 2D: {item.visual_area_percent}%)
                                    </span>
                                  )}
                                </p>
                              </div>
                            </div>

                            {/* Subtotal Payout */}
                            <div className="text-right shrink-0">
                              <span className="font-mono font-bold text-base text-emerald-600 block">
                                ~{item.subTotal.toLocaleString('vi-VN')} đ
                              </span>
                              <span className="text-[11px] text-d-on-surface-variant font-mono">
                                {item.confidence}% tin cậy
                              </span>
                            </div>
                          </div>

                          {/* Interactive Share Slider */}
                          <div className="flex items-center gap-3 pt-1 border-t border-d-border-subtle/50">
                            <span className="text-[11px] text-d-on-surface-variant shrink-0 font-medium">
                              Chỉnh tỷ lệ:
                            </span>
                            <input
                              type="range"
                              min="1"
                              max="95"
                              value={item.estimated_share_percent}
                              onChange={(e) => handleUpdateShare(item.id, e.target.value)}
                              className="w-full h-1.5 bg-d-surface-container rounded-lg appearance-none cursor-pointer accent-d-primary"
                            />
                            <span className="text-sm font-mono font-bold text-d-on-surface w-10 text-right shrink-0">
                              {item.estimated_share_percent}%
                            </span>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </div>

                {/* ── Parameter Inputs for Mixed Pile Valuation ── */}
                <div className="rounded-2xl border border-d-border-subtle bg-d-surface-container-low/60 p-4 space-y-4">
                  {/* Location Goong.io & Optional Depot Picker */}
                  <div className="space-y-2">
                    <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                      <MapPin size={14} className="text-d-primary" />
                      <span>Địa điểm thu gom thực tế:</span>
                    </label>
                    <GoongAutocomplete
                      value={userLocation.address}
                      onChange={(addr) => setUserLocation((prev) => ({ ...prev, address: addr }))}
                      onSelect={handleLocationSelect}
                      placeholder="Gõ số nhà, tên đường hoặc bấm GPS..."
                    />
                    {renderOptionalDepotSelector(null, canCreateMixedOrder)}
                  </div>

                  {/* Total Weight Input */}
                  <div className="space-y-1.5">
                    <div className="flex items-center justify-between">
                      <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                        <Scale size={14} className="text-d-primary" />
                        <span>Tổng khối lượng cả đống ước tính:</span>
                      </label>
                      <span className="text-sm font-bold text-d-primary font-mono">
                        {estimatedWeight} kg
                      </span>
                    </div>
                    <div className="flex items-center gap-2 flex-wrap">
                      <input
                        type="number"
                        min="1"
                        max="10000"
                        value={estimatedWeight}
                        onChange={(e) => setEstimatedWeight(Math.max(1, Number(e.target.value) || 1))}
                        className="w-28 px-3 py-2 rounded-xl border border-d-border-subtle bg-d-surface text-d-on-surface text-base font-bold focus:outline-d-primary text-center"
                      />
                      <div className="flex flex-wrap gap-1.5">
                        {[20, 50, 100, 200, 500].map((w) => (
                          <button
                            key={w}
                            type="button"
                            onClick={() => setEstimatedWeight(w)}
                            className={`px-3 py-1.5 rounded-xl text-sm font-bold transition-all cursor-pointer ${
                              estimatedWeight === w
                                ? 'bg-d-primary text-d-on-primary shadow-xs'
                                : 'bg-d-surface-container text-d-on-surface-variant hover:bg-d-surface-container-high'
                            }`}
                          >
                            {w} kg
                          </button>
                        ))}
                      </div>
                    </div>
                  </div>

                  {/* Quality Selector */}
                  <div className="space-y-1.5">
                    <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                      <Award size={14} className="text-d-primary" />
                      <span>Tình trạng phân loại thực tế:</span>
                    </label>
                    <div className="grid grid-cols-3 gap-2">
                      {QUALITY_CONDITIONS.map((cond) => {
                        const isSelected = qualityCondition === cond.id;
                        return (
                          <div
                            key={cond.id}
                            onClick={() => setQualityCondition(cond.id)}
                            className={`p-2.5 rounded-xl border transition-all cursor-pointer text-center ${
                              isSelected
                                ? 'border-2 border-d-primary bg-d-primary/5 shadow-xs'
                                : 'border-d-border-subtle bg-d-surface hover:bg-d-surface-container'
                            }`}
                          >
                            <span className="font-bold text-sm block text-d-on-surface">{cond.shortLabel}</span>
                          </div>
                        );
                      })}
                    </div>
                  </div>

                  {/* Fulfillment Method */}
                  <div className="grid grid-cols-2 gap-2 pt-1">
                    {FULFILLMENT_METHODS.map((f) => {
                      const isSelected = fulfillmentMethod === f.id;
                      return (
                        <div
                          key={f.id}
                          onClick={() => setFulfillmentMethod(f.id)}
                          className={`p-2.5 rounded-xl border transition-all cursor-pointer flex items-center gap-2 ${
                            isSelected
                              ? 'border-2 border-d-primary bg-d-primary/5 shadow-xs'
                              : 'border-d-border-subtle bg-d-surface hover:bg-d-surface-container'
                          }`}
                        >
                          <MaterialIcon name={f.icon} className="text-base text-d-primary" />
                          <span className="text-sm font-bold text-d-on-surface truncate">{f.label}</span>
                        </div>
                      );
                    })}
                  </div>
                </div>

                {/* ── Grand Total Payout Banner ── */}
                <div className="p-4 rounded-2xl bg-gradient-to-br from-amber-500/15 via-emerald-500/10 to-transparent border border-amber-500/30 space-y-3">
                  <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                    <div>
                      <span className="text-xs font-bold text-amber-800 dark:text-amber-300 uppercase tracking-wider block">
                        💰 Tổng giá trị AI ước tính cả đống:
                      </span>
                      <div className="text-2xl font-black text-emerald-600 font-mono mt-0.5">
                        ~{mixedPricing.totalEstimatedValue.toLocaleString('vi-VN')} đ
                      </div>
                      <p className="text-xs text-d-on-surface-variant">
                        Đơn giá bình quân: <strong className="font-mono text-d-on-surface">~{mixedPricing.averageUnitPrice.toLocaleString('vi-VN')} đ/kg</strong> (Tổng ~{estimatedWeight} kg)
                      </p>
                    </div>

                    <div className="flex flex-col sm:flex-row items-stretch sm:items-center gap-2 shrink-0">
                      <button
                        type="button"
                        disabled={!canCreateMixedOrder}
                        onClick={() => handleProceedToCreateRequest()}
                        className={`px-5 py-3 rounded-full font-bold text-sm transition-all flex items-center justify-center gap-2 shrink-0 ${
                          canCreateMixedOrder
                            ? 'bg-emerald-600 hover:bg-emerald-700 text-white shadow-md cursor-pointer'
                            : 'bg-d-surface-container text-d-on-surface-variant border border-d-border-subtle opacity-70 cursor-not-allowed'
                        }`}
                      >
                        {canCreateMixedOrder ? (
                          <>
                            <span>{chosenDepot ? `Tạo đơn gửi ${chosenDepot.name}` : 'Tạo đơn gom cả đống phế liệu'}</span>
                            <ArrowRight size={14} />
                          </>
                        ) : (
                          <>
                            <Lock size={14} />
                            <span>Đã khóa tạo đơn (Không có rác thu gom)</span>
                          </>
                        )}
                      </button>
                      <button
                        id="btn-mixed-choose-schedule"
                        type="button"
                        disabled={!canCreateMixedOrder}
                        onClick={() => handleProceedToCreateRequest(null, null, null, { focusSchedule: true })}
                        className="px-4 py-2.5 rounded-full border border-d-primary/40 bg-d-surface-container-lowest hover:bg-d-primary/10 text-d-primary font-bold text-xs transition-all flex items-center justify-center gap-1.5 cursor-pointer shrink-0 disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-d-surface-container-lowest"
                        title="Chuyển sang trang Tạo đơn để chọn ngày và khung giờ thu gom mong muốn"
                      >
                        <CalendarClock size={15} />
                        <span>Chọn ngày & giờ thu gom</span>
                      </button>
                    </div>
                  </div>
                </div>
              </div>
            );
          })()}

          {/* AI Result Card: SINGLE ITEM MODE (GIỮ NGUYÊN 100% LUỒNG ĐƠN VẬT THỂ) */}
          {aiResult && scanMode === 'single' && (() => {
            const predictions = normalizeAiPredictions(aiResult);
            const currentSelected = predictions[selectedPredictionIndex] || predictions[0];
            const chosenDepot = depotsList.find((d) => d.id === selectedDepotId) || null;
            const pricingDepot = chosenDepot || nearestDepot;
            const smartPrice = calculateSmartPriceRecommendation({
              wasteItem: currentSelected,
              nearestDepot: pricingDepot,
              weightKg: Number(estimatedWeight) || 1,
              qualityId: qualityCondition,
              fulfillment: fulfillmentMethod,
              userLocation,
            });

            return (
              <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-3xl p-6 shadow-md space-y-6">
                {/* Header Banner: Currently Selected Waste Material */}
                <div className="flex items-start justify-between gap-3 pb-4 border-b border-d-border-subtle">
                  <div className="flex items-start gap-3">
                    <div className="w-12 h-12 rounded-2xl bg-d-primary text-d-on-primary flex items-center justify-center shrink-0 shadow-sm">
                      <MaterialIcon name={currentSelected.icon || 'category'} className="text-2xl" />
                    </div>
                    <div>
                      <div className="flex items-center gap-2 flex-wrap">
                        <h3 className="font-bold text-d-on-surface text-lg">
                          {currentSelected.name_vi}
                        </h3>
                        {currentSelected.is_top1 ? (
                          <span className="inline-flex items-center gap-1 text-xs font-bold px-2 py-0.5 rounded-full bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                            🏆 Top 1 (Khuyến nghị cao nhất)
                          </span>
                        ) : (
                          <span className="inline-flex items-center gap-1 text-xs font-bold px-2 py-0.5 rounded-full bg-blue-500/10 text-blue-600 dark:text-blue-400 border border-blue-500/20">
                            Đã chọn Top {currentSelected.rank}
                          </span>
                        )}
                      </div>
                      <p className="text-sm text-d-on-surface-variant font-mono mt-0.5">
                        Mã: {currentSelected.class_key} • Độ tin cậy: {currentSelected.confidence}% • Detection: {aiResult.box_status}
                      </p>
                    </div>
                  </div>

                  {/* Recyclability Badge */}
                  <div className="shrink-0">
                    {currentSelected.is_recyclable ? (
                      <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-emerald-500/10 text-emerald-600 border border-emerald-500/20 text-sm font-bold">
                        <CheckCircle2 size={12} />
                        <span>Thu gom được</span>
                      </span>
                    ) : (
                      <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-amber-500/10 text-amber-600 border border-amber-500/20 text-sm font-bold">
                        <AlertTriangle size={12} />
                        <span>Rác không thu</span>
                      </span>
                    )}
                  </div>
                </div>

                {/* Top 3 Selector Section */}
                <div className="space-y-3">
                  <div>
                    <h4 className="font-bold text-d-on-surface text-base flex items-center gap-1.5">
                      <Layers size={16} className="text-d-primary" />
                      <span>Chọn loại phế liệu để tạo đơn (Top 3 AI nhận diện):</span>
                    </h4>
                    <p className="text-xs text-d-on-surface-variant mt-0.5">
                      Hệ thống tự động ưu tiên Top 1 có độ khớp cao nhất. Bạn có thể bấm chọn bất kỳ loại nào trong 3 gợi ý bên dưới để tạo đơn thu gom:
                    </p>
                  </div>

                  {/* Cards List for Top 3 */}
                  <div className="space-y-2">
                    {predictions.map((pred, idx) => {
                      const isSelected = selectedPredictionIndex === idx;
                      return (
                        <div
                          key={pred.class_key || idx}
                          onClick={() => setSelectedPredictionIndex(idx)}
                          className={`p-3.5 rounded-2xl border transition-all cursor-pointer flex items-center justify-between gap-3 ${
                            isSelected
                              ? 'border-2 border-d-primary bg-d-primary/5 shadow-xs ring-1 ring-d-primary/20'
                              : 'border-d-border-subtle bg-d-surface-container-low hover:border-d-primary/40 hover:bg-d-surface-container'
                          }`}
                        >
                          <div className="flex items-center gap-3 min-w-0">
                            {/* Radio check icon */}
                            <div className="shrink-0">
                              {isSelected ? (
                                <div className="w-5 h-5 rounded-full bg-d-primary text-d-on-primary flex items-center justify-center">
                                  <Check size={12} strokeWidth={3} />
                                </div>
                              ) : (
                                <div className="w-5 h-5 rounded-full border-2 border-d-border-subtle" />
                              )}
                            </div>

                            {/* Icon */}
                            <div className={`w-9 h-9 rounded-xl flex items-center justify-center shrink-0 ${
                              isSelected ? 'bg-d-primary text-d-on-primary' : 'bg-d-surface-container text-d-on-surface-variant'
                            }`}>
                              <MaterialIcon name={pred.icon || 'category'} className="text-lg" />
                            </div>

                            {/* Name & price */}
                            <div className="min-w-0 flex-1">
                              <div className="flex items-center gap-2 flex-wrap">
                                <span className="font-bold text-base text-d-on-surface break-words">
                                  {pred.name_vi}
                                </span>
                                {pred.is_top1 ? (
                                  <span className="text-[11px] font-bold px-1.5 py-0.5 rounded-md bg-amber-500/20 text-amber-700 dark:text-amber-300 shrink-0">
                                    🏆 Top 1
                                  </span>
                                ) : (
                                  <span className="text-[11px] font-semibold px-1.5 py-0.5 rounded-md bg-d-surface-container text-d-on-surface-variant shrink-0">
                                    Top {idx + 1}
                                  </span>
                                )}
                              </div>
                              <p className="text-xs text-d-on-surface-variant mt-0.5">
                                Giá tham khảo: <strong className="text-d-on-surface font-semibold">{pred.price_range}</strong>
                              </p>
                            </div>
                          </div>

                          {/* Confidence & Action */}
                          <div className="flex items-center gap-3 shrink-0">
                            <div className="text-right">
                              <span className={`font-mono font-bold text-base block ${
                                isSelected ? 'text-d-primary' : 'text-d-on-surface-variant'
                              }`}>
                                {pred.confidence}%
                              </span>
                              <span className="text-[11px] text-d-on-surface-variant">độ khớp</span>
                            </div>

                            {(() => {
                              const isPredCollectible = isCollectibleWasteItem(pred);
                              return (
                                <button
                                  type="button"
                                  disabled={!isPredCollectible}
                                  onClick={(e) => {
                                    e.stopPropagation();
                                    if (!isPredCollectible) return;
                                    setSelectedPredictionIndex(idx);
                                    handleProceedToCreateRequest(pred);
                                  }}
                                  className={`px-3 py-1.5 rounded-full text-sm font-bold transition-all shrink-0 inline-flex items-center gap-1.5 ${
                                    !isPredCollectible
                                      ? 'bg-amber-500/15 text-amber-700 dark:text-amber-400 border border-amber-500/30 opacity-80 cursor-not-allowed'
                                      : isSelected
                                        ? 'bg-d-primary text-d-on-primary shadow-xs hover:bg-[#385500] cursor-pointer'
                                        : 'bg-d-surface-container text-d-on-surface hover:bg-d-primary/10 hover:text-d-primary cursor-pointer'
                                  }`}
                                >
                                  {!isPredCollectible ? (
                                    <>
                                      <Lock size={13} />
                                      <span>Không thu gom</span>
                                    </>
                                  ) : (
                                    <span>{isSelected ? 'Tạo đơn ngay' : 'Chọn tạo đơn'}</span>
                                  )}
                                </button>
                              );
                            })()}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </div>

                {/* Confidence Meter for selected */}
                <div className="space-y-1.5 pt-2 border-t border-d-border-subtle">
                  <div className="flex justify-between text-sm font-bold">
                    <span className="text-d-on-surface">Độ tin cậy của lựa chọn ({currentSelected.name_vi}):</span>
                    <span className="text-d-primary font-mono text-base">{currentSelected.confidence}%</span>
                  </div>
                  <div className="w-full h-2.5 bg-d-surface-container rounded-full overflow-hidden">
                    <div
                      className="h-full bg-d-primary transition-all duration-500 rounded-full"
                      style={{ width: `${Math.min(currentSelected.confidence, 100)}%` }}
                    />
                  </div>
                </div>

                {/* ── Dynamic AI Market Pricing Recommendation Engine ── */}
                {!currentSelected.is_recyclable ? (
                  /* Card từ chối rác không thu mua */
                  <div className="p-4 rounded-2xl bg-amber-500/10 border border-amber-500/20 space-y-2">
                    <div className="flex items-center gap-2 text-amber-700 dark:text-amber-400 font-bold text-base">
                      <AlertTriangle size={18} />
                      <span>Danh mục không thu gom ({currentSelected.name_vi})</span>
                    </div>
                    <div className="text-lg font-bold text-d-on-surface">
                      Mức giá: Không thu mua
                    </div>
                    <p className="text-sm text-d-on-surface-variant leading-relaxed">
                      {currentSelected.recycling_tip || 'Vật phẩm này không thuộc danh mục phế liệu tái chế của ReTrack. Vui lòng cho vào túi rác sinh hoạt đô thị hoặc ủ phân vi sinh.'}
                    </p>
                  </div>
                ) : (
                  /* Khối tương tác tính giá thị trường AI */
                  <div className="rounded-3xl border border-emerald-500/30 bg-d-surface-container-low/70 p-5 space-y-5 shadow-xs">
                    {/* Header: AI Market Valuation Tool */}
                    <div className="flex items-start justify-between gap-3 pb-3 border-b border-d-border-subtle">
                      <div className="flex items-center gap-2.5">
                        <div className="w-9 h-9 rounded-xl bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 flex items-center justify-center shrink-0">
                          <Calculator size={18} />
                        </div>
                        <div>
                          <h4 className="font-bold text-d-on-surface text-base flex items-center gap-1.5">
                            <span>Định giá & Gợi ý thị trường thông minh AI</span>
                          </h4>
                          <p className="text-xs text-d-on-surface-variant">
                            Tính toán giá thu mua tối ưu theo địa điểm thật (Goong.io), khối lượng và tình trạng
                          </p>
                        </div>
                      </div>
                      <span className="shrink-0 inline-flex items-center gap-1 text-[11px] font-bold px-2 py-0.5 rounded-full bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 border border-emerald-500/30">
                        <Coins size={11} />
                        <span>Dữ liệu thực tế</span>
                      </span>
                    </div>

                    {/* Trường 1: Địa điểm thu gom thực tế (Goong.io) & Chọn kho vựa (Tùy chọn) */}
                    <div className="space-y-2">
                      <div className="flex items-center justify-between">
                        <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                          <MapPin size={14} className="text-d-primary" />
                          <span>Địa điểm thu mua thực tế:</span>
                        </label>
                        {isCalculatingDistance && (
                          <span className="text-xs text-d-primary flex items-center gap-1 font-semibold animate-pulse">
                            <Loader2 size={12} className="animate-spin" /> Đang tính cự ly Goong...
                          </span>
                        )}
                      </div>
                      <GoongAutocomplete
                        value={userLocation.address}
                        onChange={(addr) => setUserLocation((prev) => ({ ...prev, address: addr }))}
                        onSelect={handleLocationSelect}
                        placeholder="Gõ số nhà, tên đường hoặc bấm biểu tượng GPS định vị vị trí..."
                      />
                      {renderOptionalDepotSelector(currentSelected)}
                    </div>

                    {/* Trường 2: Khối lượng ước tính */}
                    <div className="space-y-1.5">
                      <div className="flex items-center justify-between">
                        <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                          <Scale size={14} className="text-d-primary" />
                          <span>Khối lượng ước tính ({currentSelected.unit || 'kg'}):</span>
                        </label>
                        <span className="text-sm font-bold text-d-primary">
                          {estimatedWeight} {currentSelected.unit || 'kg'}
                        </span>
                      </div>
                      <div className="flex items-center gap-2 flex-wrap">
                        <div className="relative">
                          <input
                            type="number"
                            min="1"
                            max="5000"
                            value={estimatedWeight}
                            onChange={(e) => setEstimatedWeight(Math.max(1, Number(e.target.value) || 1))}
                            className="w-28 px-3 py-2 rounded-xl border border-d-border-subtle bg-d-surface text-d-on-surface text-base font-bold focus:outline-d-primary text-center"
                          />
                        </div>
                        <div className="flex flex-wrap gap-1.5">
                          {[5, 10, 20, 50, 100].map((w) => (
                            <button
                              key={w}
                              type="button"
                              onClick={() => setEstimatedWeight(w)}
                              className={`px-3 py-1.5 rounded-xl text-sm font-bold transition-all cursor-pointer ${
                                estimatedWeight === w
                                  ? 'bg-d-primary text-d-on-primary shadow-xs'
                                  : 'bg-d-surface-container text-d-on-surface-variant hover:bg-d-surface-container-high'
                              }`}
                            >
                              {w} kg
                            </button>
                          ))}
                        </div>
                      </div>
                    </div>

                    {/* Trường 3: Tình trạng phân loại chất lượng */}
                    <div className="space-y-1.5">
                      <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                        <Award size={14} className="text-d-primary" />
                        <span>Tình trạng phân loại thực tế:</span>
                      </label>
                      <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                        {QUALITY_CONDITIONS.map((cond) => {
                          const isSelected = qualityCondition === cond.id;
                          return (
                            <div
                              key={cond.id}
                              onClick={() => setQualityCondition(cond.id)}
                              className={`p-3 rounded-2xl border transition-all cursor-pointer flex flex-col justify-between gap-1.5 ${
                                isSelected
                                  ? 'border-2 border-d-primary bg-d-primary/5 shadow-xs ring-1 ring-d-primary/20'
                                  : 'border-d-border-subtle bg-d-surface-container-low hover:border-d-primary/30'
                              }`}
                            >
                              <div className="flex items-center justify-between">
                                <span className="font-bold text-sm text-d-on-surface">{cond.shortLabel}</span>
                                {isSelected ? (
                                  <div className="w-4 h-4 rounded-full bg-d-primary text-d-on-primary flex items-center justify-center">
                                    <Check size={10} strokeWidth={3} />
                                  </div>
                                ) : (
                                  <div className="w-4 h-4 rounded-full border border-d-border-subtle" />
                                )}
                              </div>
                              <p className="text-[11px] text-d-on-surface-variant leading-tight">{cond.desc}</p>
                            </div>
                          );
                        })}
                      </div>
                    </div>

                    {/* Trường 4: Hình thức thu gom */}
                    <div className="space-y-1.5">
                      <label className="text-sm font-bold text-d-on-surface flex items-center gap-1.5">
                        <Truck size={14} className="text-d-primary" />
                        <span>Hình thức bàn giao thu gom:</span>
                      </label>
                      <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                        {FULFILLMENT_METHODS.map((method) => {
                          const isSelected = fulfillmentMethod === method.id;
                          return (
                            <div
                              key={method.id}
                              onClick={() => setFulfillmentMethod(method.id)}
                              className={`p-3 rounded-2xl border transition-all cursor-pointer flex items-center gap-3 ${
                                isSelected
                                  ? 'border-2 border-d-primary bg-d-primary/5 shadow-xs ring-1 ring-d-primary/20'
                                  : 'border-d-border-subtle bg-d-surface-container-low hover:border-d-primary/30'
                              }`}
                            >
                              <div className={`w-9 h-9 rounded-xl flex items-center justify-center shrink-0 ${
                                isSelected ? 'bg-d-primary text-d-on-primary' : 'bg-d-surface-container text-d-on-surface-variant'
                              }`}>
                                <MaterialIcon name={method.icon} className="text-lg" />
                              </div>
                              <div className="min-w-0">
                                <div className="flex items-center justify-between">
                                  <p className="font-bold text-sm text-d-on-surface truncate">{method.label}</p>
                                  {isSelected && <Check size={12} className="text-d-primary stroke-[3]" />}
                                </div>
                                <p className="text-[11px] text-d-on-surface-variant line-clamp-1 mt-0.5">{method.desc}</p>
                              </div>
                            </div>
                          );
                        })}
                      </div>
                    </div>

                    {/* KẾT QUẢ ĐỀ XUẤT GIÁ THỊ TRƯỜNG THÔNG MINH (BANNER) */}
                    <div className="p-4 rounded-2xl bg-gradient-to-br from-emerald-500/15 via-emerald-500/5 to-transparent border border-emerald-500/30 space-y-3">
                      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                        <div>
                          <div className="flex items-center gap-1.5 text-sm font-bold text-emerald-800 dark:text-emerald-300">
                            <Coins size={15} />
                            <span>MỨC GIÁ THỊ TRƯỜNG AI KHUYẾN NGHỊ:</span>
                          </div>
                          <div className="text-2xl font-black text-d-on-surface tracking-tight mt-0.5 flex items-baseline gap-1">
                            <span>{smartPrice.recommendedUnitPrice.toLocaleString('vi-VN')}</span>
                            <span className="text-sm font-bold text-d-on-surface-variant">đ/{currentSelected.unit || 'kg'}</span>
                          </div>
                        </div>

                        <div className="sm:text-right bg-white dark:bg-d-surface-container-low p-2.5 rounded-xl border border-emerald-500/20 shadow-xs">
                          <span className="text-xs font-semibold text-d-on-surface-variant block">
                            Ước tính số tiền thực nhận (~{estimatedWeight} {currentSelected.unit || 'kg'}):
                          </span>
                          <span className="text-lg font-black text-emerald-600 dark:text-emerald-400">
                            ~ {smartPrice.estimatedTotal.toLocaleString('vi-VN')} đ
                          </span>
                        </div>
                      </div>

                      {/* Source tag & Breakdown Toggle */}
                      <div className="flex items-center justify-between pt-2 border-t border-emerald-500/20 text-sm flex-wrap gap-2">
                        <span className="text-xs text-d-on-surface-variant flex items-center gap-1">
                          <CheckCircle2 size={12} className="text-emerald-600" />
                          {smartPrice.priceSource === 'DEPOT_PUBLISHED'
                            ? `Khớp trực tiếp từ bảng giá niêm yết của ${chosenDepot ? `kho đã chọn (${chosenDepot.name})` : pricingDepot?.name}`
                            : 'Tham chiếu theo bảng giá thị trường chuẩn ReTrack'}
                        </span>
                        <button
                          type="button"
                          onClick={() => setShowPricingBreakdown(!showPricingBreakdown)}
                          className="text-xs font-bold text-emerald-700 dark:text-emerald-400 hover:underline flex items-center gap-0.5 cursor-pointer"
                        >
                          <span>{showPricingBreakdown ? 'Thu gọn' : 'Xem công thức định giá'}</span>
                          {showPricingBreakdown ? <ChevronUp size={13} /> : <ChevronDown size={13} />}
                        </button>
                      </div>

                      {/* Detailed Pricing Breakdown Accordion */}
                      {showPricingBreakdown && smartPrice.breakdown && (
                        <div className="p-3 rounded-xl bg-d-surface-container-lowest border border-d-border-subtle text-sm space-y-1.5 animate-fadeIn">
                          <p className="font-bold text-d-on-surface text-xs flex items-center gap-1">
                            <Info size={12} className="text-d-primary" />
                            <span>Bóc tách công thức định giá phế liệu thực tế (Zero Hallucination):</span>
                          </p>
                          <div className="space-y-1 text-xs">
                            <div className="flex justify-between text-d-on-surface-variant">
                              <span>• Giá cơ sở ({smartPrice.priceSource === 'DEPOT_PUBLISHED' ? `Kho ${pricingDepot?.name}` : 'Thị trường chuẩn'}):</span>
                              <span className="font-mono font-bold text-d-on-surface">{smartPrice.breakdown.basePrice.toLocaleString('vi-VN')} đ/kg</span>
                            </div>
                            <div className="flex justify-between text-d-on-surface-variant">
                              <span>• Tình trạng ({smartPrice.breakdown.qualityLabel}):</span>
                              <span className={`font-mono font-bold ${smartPrice.breakdown.qualityAdjustment >= 0 ? 'text-emerald-600' : 'text-amber-600'}`}>
                                {smartPrice.breakdown.qualityAdjustment >= 0 ? '+' : ''}{smartPrice.breakdown.qualityAdjustment.toLocaleString('vi-VN')} đ/kg ({smartPrice.breakdown.qualityRatePercent > 0 ? `+${smartPrice.breakdown.qualityRatePercent}%` : `${smartPrice.breakdown.qualityRatePercent}%`})
                              </span>
                            </div>
                            {smartPrice.breakdown.volumeIncentivePerKg > 0 && (
                              <div className="flex justify-between text-d-on-surface-variant">
                                <span>• Trợ giá số lượng lớn ({smartPrice.breakdown.weightKg} kg):</span>
                                <span className="font-mono font-bold text-emerald-600">+{smartPrice.breakdown.volumeIncentivePerKg.toLocaleString('vi-VN')} đ/kg</span>
                              </div>
                            )}
                            <div className="flex justify-between text-d-on-surface-variant">
                              <span>• Chi phí điều phối xe ({fulfillmentMethod === 'DOORSTEP' ? `Tận nơi · ${smartPrice.distanceKm ? `${smartPrice.distanceKm} km` : '~2.5 km'}` : 'Tự mang đến kho'}):</span>
                              <span className="font-mono font-bold text-d-on-surface">
                                {smartPrice.breakdown.logisticsDeductionPerKg > 0
                                  ? `-${smartPrice.breakdown.logisticsDeductionPerKg.toLocaleString('vi-VN')} đ/kg`
                                  : '0 đ (Miễn phí điều phối)'}
                              </span>
                            </div>
                            <div className="pt-1.5 border-t border-d-border-subtle flex justify-between font-bold text-d-on-surface">
                              <span>= Đơn giá khuyến nghị chốt:</span>
                              <span className="font-mono text-emerald-600 text-sm">{smartPrice.recommendedUnitPrice.toLocaleString('vi-VN')} đ/kg</span>
                            </div>
                          </div>
                        </div>
                      )}
                    </div>
                  </div>
                )}

                {/* ── Khối Lời khuyên & Chiến lược tối ưu giá bán từ AI (Logic thực tế, không hallucination) ── */}
                {currentSelected.is_recyclable && (
                  <div className="rounded-2xl border border-blue-500/30 bg-blue-500/5 p-4 space-y-3">
                    <div className="flex items-center gap-2 text-blue-700 dark:text-blue-300 font-bold text-sm uppercase tracking-wider">
                      <Lightbulb size={16} className="text-amber-500" />
                      <span>Lời khuyên & Chiến lược tối ưu giá từ AI</span>
                    </div>

                    <div className="space-y-2.5 text-sm">
                      {/* Lời khuyên 1: Xử lý vật lý đạt Hạng A */}
                      <div className="flex items-start gap-2.5 bg-d-surface-container-lowest/80 p-3 rounded-xl border border-blue-500/15">
                        <div className="w-6 h-6 rounded-lg bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 flex items-center justify-center shrink-0 mt-0.5">
                          <ShieldCheck size={14} />
                        </div>
                        <div className="min-w-0">
                          <span className="font-bold text-d-on-surface block">
                            Chuẩn bị vật phẩm đạt Hạng A (+8% giá):
                          </span>
                          <p className="text-d-on-surface-variant leading-relaxed mt-0.5">
                            {currentSelected.recycling_tip || 'Làm sạch cặn bẩn, giữ khô ráo và gấp dẹp gọn gàng để kho vựa phân loại Hạng A.'}
                          </p>
                        </div>
                      </div>

                      {/* Lời khuyên 2: Tối ưu khối lượng & Miễn cước xe */}
                      <div className="flex items-start gap-2.5 bg-d-surface-container-lowest/80 p-3 rounded-xl border border-blue-500/15">
                        <div className="w-6 h-6 rounded-lg bg-amber-500/15 text-amber-600 dark:text-amber-400 flex items-center justify-center shrink-0 mt-0.5">
                          <Scale size={14} />
                        </div>
                        <div className="min-w-0">
                          <span className="font-bold text-d-on-surface block">
                            Khối lượng & Miễn cước vận chuyển:
                          </span>
                          <p className="text-d-on-surface-variant leading-relaxed mt-0.5">
                            {Number(estimatedWeight) < 20 ? (
                              <span>
                                Khối lượng hiện tại (~{estimatedWeight} kg) còn ít. Khi gom thêm đến <strong>20 – 30 kg</strong>, bạn sẽ được <strong>miễn 100% cước điều phối xe tận nhà</strong> và nhận thêm <strong>trợ giá số lượng lớn (+2.5% đến +5%)</strong>.
                              </span>
                            ) : Number(estimatedWeight) < 30 ? (
                              <span>
                                Khối lượng (~{estimatedWeight} kg) đã nhận trợ giá +2.5%! Tích lũy thêm đến <strong>30 kg</strong> để được <strong>miễn phí hoàn toàn chi phí điều phối xe tận nơi</strong>.
                              </span>
                            ) : (
                              <span>
                                Khối lượng xuất sắc (~{estimatedWeight} kg)! Đơn hàng của bạn được <strong>miễn phí 100% cước điều phối</strong> và nhận trợ giá số lượng lớn.
                              </span>
                            )}
                          </p>
                        </div>
                      </div>

                      {/* Lời khuyên 3: Hình thức bàn giao tối ưu */}
                      {pricingDepot && (
                        <div className="flex items-start gap-2.5 bg-d-surface-container-lowest/80 p-3 rounded-xl border border-blue-500/15">
                          <div className="w-6 h-6 rounded-lg bg-blue-500/15 text-blue-600 dark:text-blue-400 flex items-center justify-center shrink-0 mt-0.5">
                            <Store size={14} />
                          </div>
                          <div className="min-w-0">
                            <span className="font-bold text-d-on-surface block">
                              {chosenDepot ? `Kho bạn đã chọn (${chosenDepot.name}):` : `Kho vựa gần bạn (${pricingDepot.name}):`}
                            </span>
                            <p className="text-d-on-surface-variant leading-relaxed mt-0.5">
                              Kho cách bạn <strong>{pricingDepot.routingDistanceKm != null ? `${pricingDepot.routingDistanceKm.toFixed(1)} km` : '~2.0 km'}</strong>. Nếu tiện đường, bạn có thể chọn hình thức <em>'Tự mang đến kho vựa'</em> để nhận trọn 100% giá thu mua cao nhất của vựa.
                            </p>
                          </div>
                        </div>
                      )}
                    </div>
                  </div>
                )}

                {/* ── AI Price Trend Forecasting & Optimal Timing Engine ── */}
                {currentSelected.is_recyclable && (
                  <PriceForecastWidget
                    initialMaterial={currentSelected.material_type || 'CARDBOARD'}
                    weightKg={Number(estimatedWeight) || 15}
                    onApplyPrice={null}
                    className="mt-3"
                  />
                )}

                {/* OCR Text if detected */}
                {aiResult.ocr_text && (
                  <div className="p-3.5 rounded-xl bg-d-surface-container-lowest border border-d-border-subtle text-sm space-y-1">
                    <span className="font-bold text-d-on-surface flex items-center gap-1.5">
                      <MaterialIcon name="document_scanner" className="text-base text-d-primary" />
                      <span>Chữ / Nhãn hiệu nhận diện trên ảnh (OCR):</span>
                    </span>
                    <p className="text-d-on-surface-variant font-mono bg-d-surface-container-low p-2 rounded-lg break-all">
                      "{aiResult.ocr_text}"
                    </p>
                  </div>
                )}

                {/* Primary Call to Action */}
                {(() => {
                  const isCurrentCollectible = isCollectibleWasteItem(currentSelected);
                  return (
                    <div className="pt-2 space-y-2.5">
                      <button
                        id="btn-proceed-create-request"
                        type="button"
                        disabled={!isCurrentCollectible}
                        onClick={() => handleProceedToCreateRequest(currentSelected, smartPrice)}
                        className={`w-full py-3.5 px-6 rounded-full font-bold text-base transition-all flex items-center justify-center gap-2 ${
                          isCurrentCollectible
                            ? 'bg-d-primary text-d-on-primary shadow-md hover:bg-[#385500] active:scale-95 cursor-pointer'
                            : 'bg-amber-500/15 text-amber-800 dark:text-amber-300 border border-amber-500/30 opacity-85 cursor-not-allowed'
                        }`}
                      >
                        {isCurrentCollectible ? (
                          <>
                            <span>
                              {chosenDepot
                                ? `Tạo đơn gửi ${chosenDepot.name} (${smartPrice.recommendedUnitPrice.toLocaleString('vi-VN')} đ/kg)`
                                : `Tạo đơn với mức giá đề xuất này (${smartPrice.recommendedUnitPrice.toLocaleString('vi-VN')} đ/kg)`}
                            </span>
                            <ArrowRight size={16} />
                          </>
                        ) : (
                          <>
                            <Lock size={16} />
                            <span>Đã khóa tạo đơn — {currentSelected.name_vi} không thuộc danh mục thu gom</span>
                          </>
                        )}
                      </button>

                      <button
                        id="btn-single-choose-schedule"
                        type="button"
                        disabled={!isCurrentCollectible}
                        onClick={() => handleProceedToCreateRequest(currentSelected, smartPrice, null, { focusSchedule: true })}
                        className="w-full py-2.5 px-5 rounded-full border border-d-primary/40 bg-d-surface-container-lowest hover:bg-d-primary/10 text-d-primary font-bold text-sm transition-all flex items-center justify-center gap-2 cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed disabled:hover:bg-d-surface-container-lowest"
                      >
                        <CalendarClock size={16} />
                        <span>
                          {isCurrentCollectible
                            ? 'Muốn chọn giờ thu gom? Chọn ngày & khung giờ tại trang Tạo đơn'
                            : 'Không thể đặt lịch thu gom cho loại rác không thu mua'}
                        </span>
                        {isCurrentCollectible && <ArrowRight size={14} />}
                      </button>
                    </div>
                  );
                })()}
              </div>
            );
          })()}
        </div>
      </div>
    </div>
  );
}

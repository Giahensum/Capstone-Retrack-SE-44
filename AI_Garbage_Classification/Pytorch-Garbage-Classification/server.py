import os
import io
import re
import time
import base64
import logging
import unicodedata
from functools import lru_cache
from typing import Optional, List
from fastapi import FastAPI, File, UploadFile, HTTPException, Form
from fastapi.middleware.cors import CORSMiddleware
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel
import torch
import torchvision.transforms as transforms
from torchvision import models
from torchvision.ops import nms
from PIL import Image
import numpy as np
import cv2
from ultralytics import YOLO
import easyocr

logging.basicConfig(level=logging.INFO, format="%(asctime)s [%(levelname)s] %(message)s")
logger = logging.getLogger("retrack-ai")

# ── 1. Danh mục 12 nhóm rác & Metadata chi tiết cho ReTrack ──
CLASSES = [
    'battery', 'biological', 'brown-glass', 'cardboard', 'clothes',
    'green-glass', 'metal', 'paper', 'plastic', 'shoes', 'trash', 'white-glass',
]
CLASS_IDX = {c: i for i, c in enumerate(CLASSES)}

METADATA = {
    'cardboard': {
        'name_vi': 'Bìa Carton & Thùng giấy',
        'material_type': 'CARDBOARD',
        'is_recyclable': True,
        'icon': 'category',
        'unit': 'kg',
        'price_range': '3.000 - 5.500 đ/kg',
        'tip': 'Tháo dỡ băng keo, ép dẹp các thùng carton phẳng và giữ khô ráo để đạt khối lượng và mức giá tốt nhất.',
        'suggested_desc': 'Có phế liệu bìa carton và thùng giấy cũ đã gấp gọn, tình trạng khô ráo cần kho vựa thu gom.',
    },
    'paper': {
        'name_vi': 'Giấy vụn, Báo & Sách vở',
        'material_type': 'PAPER',
        'is_recyclable': True,
        'icon': 'description',
        'unit': 'kg',
        'price_range': '3.500 - 6.000 đ/kg',
        'tip': 'Sách báo cũ, tài liệu photo giấy A4 văn phòng nên buộc thành từng cọc phẳng phiu, tránh dính nước hoặc bùn đất.',
        'suggested_desc': 'Khoảng một số cọc sách báo cũ, tài liệu giấy văn phòng và giấy vụn gia đình cần bán thanh lý.',
    },
    'plastic': {
        'name_vi': 'Nhựa tái chế (Chai PET, Can nhựa, Hộp)',
        'material_type': 'PET',
        'is_recyclable': True,
        'icon': 'recycling',
        'unit': 'kg',
        'price_range': '6.000 - 11.000 đ/kg',
        'tip': 'Đổ sạch chất lỏng dư thừa, giẫm bẹp vỏ chai để giảm thể tích cồng kềnh giúp gom được nhiều hơn.',
        'suggested_desc': 'Bao tải chai nhựa PET đựng nước sạch, can dầu ăn và đồ nhựa gia dụng cũ đã rửa sơ và ép bẹp.',
    },
    'metal': {
        'name_vi': 'Kim loại (Lon nhôm, Sắt thép, Đồ cũ)',
        'material_type': 'ALUMINUM',
        'is_recyclable': True,
        'icon': 'hardware',
        'unit': 'kg',
        'price_range': '16.000 - 28.000 đ/kg (Lon nhôm) / 8.000 - 13.000 đ/kg (Sắt)',
        'tip': 'Tách riêng vỏ lon nhôm mềm (lon bia, nước ngọt) và kim loại sắt vụn để nhân viên cân tính giá chính xác nhất.',
        'suggested_desc': 'Phế liệu vỏ lon nhôm nước ngọt, sắt vụn và một số vật dụng kim loại cũ gia đình dọn dẹp cần bán.',
    },
    'battery': {
        'name_vi': 'Pin & Ắc quy cũ (Rác nguy hại)',
        'material_type': 'ELECTRONIC_WASTE',
        'is_recyclable': True,
        'icon': 'battery_alert',
        'unit': 'kg',
        'price_range': '10.000 - 30.000 đ/kg',
        'tip': 'Rác thải điện tử có chứa hóa chất. Hãy dán băng keo bọc hai đầu cực, đựng trong hộp nhựa kín tránh ẩm và va chạm mạnh.',
        'suggested_desc': 'Pin phế liệu đã qua sử dụng và ắc quy cũ cần bàn giao kho thu gom xử lý theo tiêu chuẩn môi trường.',
    },
    'brown-glass': {
        'name_vi': 'Thủy tinh màu nâu (Chai bia, Dược phẩm)',
        'material_type': 'OTHER',
        'is_recyclable': True,
        'icon': 'wine_bar',
        'unit': 'chai/kg',
        'price_range': '500 - 1.500 đ/vỏ chai',
        'tip': 'Xếp vỏ chai đứng ngay ngắn trong thùng/két nhựa hoặc thùng carton để tránh va đập vỡ gây nguy hiểm.',
        'suggested_desc': 'Vỏ chai thủy tinh nâu (chai bia, nước sâm) còn nguyên vẹn cần bán thanh lý cho kho tái chế.',
    },
    'green-glass': {
        'name_vi': 'Thủy tinh màu xanh lá (Rượu vang, Nước giải khát)',
        'material_type': 'OTHER',
        'is_recyclable': True,
        'icon': 'wine_bar',
        'unit': 'chai/kg',
        'price_range': '500 - 1.500 đ/vỏ chai',
        'tip': 'Kiểm tra chai còn nguyên miệng và thân; giữ chai sạch sẽ trước khi đưa vào thùng lưu trữ.',
        'suggested_desc': 'Chai thủy tinh màu xanh lá các loại còn nguyên vẹn cần vựa thu gom.',
    },
    'white-glass': {
        'name_vi': 'Thủy tinh trắng trong suốt',
        'material_type': 'OTHER',
        'is_recyclable': True,
        'icon': 'wine_bar',
        'unit': 'chai/kg',
        'price_range': '500 - 1.500 đ/vỏ chai',
        'tip': 'Rửa sạch cặn bên trong, tháo nắp kim loại/nhựa để kho vựa thu gom nhanh chóng phân loại.',
        'suggested_desc': 'Chai lọ thủy tinh trắng trong suốt các loại đã súc sạch nước cần thu gom.',
    },
    'clothes': {
        'name_vi': 'Quần áo cũ & Vải vụn',
        'material_type': 'OTHER',
        'is_recyclable': True,
        'icon': 'checkroom',
        'unit': 'kg',
        'price_range': '2.000 - 5.000 đ/kg',
        'tip': 'Quần áo còn lành lặn có thể tái sử dụng/từ thiện; vải rách gom vào bao sạch để bán làm nguyên liệu tái chế sợi.',
        'suggested_desc': 'Thanh lý quần áo cũ dọn tủ và vải vụn gia đình đã đóng thành bao tải.',
    },
    'shoes': {
        'name_vi': 'Giày dép cũ',
        'material_type': 'OTHER',
        'is_recyclable': False,
        'icon': 'footwear',
        'unit': 'đôi/kg',
        'price_range': 'Thương lượng tùy vựa',
        'tip': 'Một số loại giày da/thể thao còn lành có thể được kho mua chọn lọc; nếu hỏng nát nên bỏ rác sinh hoạt.',
        'suggested_desc': 'Một số đôi giày dép cũ gia đình cần thanh lý khi dọn kho.',
    },
    'biological': {
        'name_vi': 'Rác hữu cơ / Thức ăn thừa',
        'material_type': 'OTHER',
        'is_recyclable': False,
        'icon': 'eco',
        'unit': 'N/A',
        'price_range': 'Không thu mua',
        'tip': 'Rác hữu cơ dễ phân hủy sinh học. Thích hợp để ủ phân compost cho cây trồng, không thuộc diện thu gom phế liệu.',
        'suggested_desc': '',
    },
    'trash': {
        'name_vi': 'Rác thải hỗn hợp / Không tái chế',
        'material_type': 'OTHER',
        'is_recyclable': False,
        'icon': 'delete_sweep',
        'unit': 'N/A',
        'price_range': 'Không thu mua',
        'tip': 'Vật phẩm này không thuộc danh mục phế liệu tái chế của ReTrack. Vui lòng cho vào túi rác sinh hoạt đô thị.',
        'suggested_desc': '',
    },
}

# ── 2. Khởi tạo Models (EfficientNet-B4, YOLOv8n, EasyOCR) ──
BASE_DIR = os.path.dirname(os.path.abspath(__file__))

# Hỗ trợ tự động nạp Model Custom (YOLO custom hoặc Classifier custom)
# Ưu tiên: Biến môi trường -> File custom (best.pt, custom_model.pth) -> File mặc định
CUSTOM_YOLO_CANDIDATES = [
    os.environ.get('RETRACK_YOLO_PATH'),
    os.path.join(BASE_DIR, 'best.pt'),
    os.path.join(BASE_DIR, 'yolov8_custom.pt'),
    os.path.join(BASE_DIR, 'yolov8n.pt'),
]
YOLO_PATH = next((p for p in CUSTOM_YOLO_CANDIDATES if p and os.path.exists(p)), 'yolov8n.pt')

CUSTOM_WEIGHTS_CANDIDATES = [
    os.environ.get('RETRACK_MODEL_PATH'),
    os.path.join(BASE_DIR, 'custom_model.pth'),
    os.path.join(BASE_DIR, 'model.pth'),
]
WEIGHTS_PATH = next((p for p in CUSTOM_WEIGHTS_CANDIDATES if p and os.path.exists(p)), os.path.join(BASE_DIR, 'model.pth'))

# ── 2.1. Nạp Custom Trained Model (Vision Transformer + Group DETR Checkpoint: weights.pt) ──
CUSTOM_VIT_DETR_CANDIDATES = [
    os.environ.get('RETRACK_CUSTOM_WEIGHTS'),
    os.path.join(BASE_DIR, 'weights.pt'),
]
CUSTOM_VIT_DETR_PATH = next((p for p in CUSTOM_VIT_DETR_CANDIDATES if p and os.path.exists(p)), None)
custom_model_meta = None
if CUSTOM_VIT_DETR_PATH and os.path.exists(CUSTOM_VIT_DETR_PATH):
    try:
        logger.info(f"Kiem tra & nap Custom Model Checkpoint tu {CUSTOM_VIT_DETR_PATH}...")
        custom_ckpt = torch.load(CUSTOM_VIT_DETR_PATH, map_location='cpu', weights_only=False)
        custom_args = custom_ckpt.get('args', {})
        custom_layers_count = len(custom_ckpt.get('model', {}))
        epochs_val = custom_args.get('epochs', 100) if isinstance(custom_args, dict) else getattr(custom_args, 'epochs', 100)
        batch_size_val = custom_args.get('batch_size', 16) if isinstance(custom_args, dict) else getattr(custom_args, 'batch_size', 16)
        lr_val = custom_args.get('lr', 0.0001) if isinstance(custom_args, dict) else getattr(custom_args, 'lr', 0.0001)
        ia_bce_loss_val = custom_args.get('ia_bce_loss', True) if isinstance(custom_args, dict) else getattr(custom_args, 'ia_bce_loss', True)
        group_detr_val = custom_args.get('group_detr', 13) if isinstance(custom_args, dict) else getattr(custom_args, 'group_detr', 13)
        dataset_origin_val = custom_args.get('dataset_file', 'roboflow') if isinstance(custom_args, dict) else getattr(custom_args, 'dataset_file', 'roboflow')

        custom_model_meta = {
            "status": "ready",
            "weights_file": os.path.basename(CUSTOM_VIT_DETR_PATH),
            "file_size_mb": round(os.path.getsize(CUSTOM_VIT_DETR_PATH) / (1024 * 1024), 1),
            "architecture": "Vision Transformer (ViT-Small) + Group Deformable DETR",
            "classes_count": 13,
            "total_layers": custom_layers_count,
            "epochs_trained": epochs_val,
            "batch_size": batch_size_val,
            "initial_lr": lr_val,
            "ia_bce_loss": ia_bce_loss_val,
            "group_detr": group_detr_val,
            "dataset_origin": f"Roboflow Universe Custom Scrap Dataset ({dataset_origin_val})",
        }
        logger.info(f"Custom Model ViT-DETR (13 classes, {custom_layers_count} layers) da san sang!")
    except Exception as e:
        logger.warning(f"Loi khi doc custom weights.pt: {e}")

DEVICE = torch.device('cuda' if torch.cuda.is_available() else 'cpu')
logger.info(f"Khoi tao ReTrack AI tren thiet bi: {DEVICE}")
logger.info(f"Using YOLO Model: {YOLO_PATH}")
logger.info(f"Using Classifier Weights: {WEIGHTS_PATH}")

logger.info("Dang khoi tao EfficientNet-B4...")
classifier_model = models.efficientnet_b4(weights=None)
classifier_model.classifier[1] = torch.nn.Linear(classifier_model.classifier[1].in_features, 12)

if os.path.exists(WEIGHTS_PATH):
    logger.info(f"Loading weights tu {WEIGHTS_PATH}...")
    try:
        loaded = torch.load(WEIGHTS_PATH, map_location='cpu', weights_only=False)
        if isinstance(loaded, dict):
            classifier_model.load_state_dict(loaded)
        else:
            classifier_model = loaded
        logger.info("Tai model EfficientNet-B4 thanh cong!")
    except Exception as e:
        logger.error(f"Loi tai model weights: {e}")
        if os.environ.get('AI_REQUIRE_WEIGHTS', '').lower() == 'true':
            raise RuntimeError('Không nạp được model.pth; dừng dịch vụ AI container.') from e
else:
    logger.warning(f"Khong tim thay weights o {WEIGHTS_PATH}!")
    if os.environ.get('AI_REQUIRE_WEIGHTS', '').lower() == 'true':
        raise RuntimeError('Thiếu model.pth; cần mount model đã huấn luyện trước khi chạy container.')
classifier_model.eval()
classifier_model = classifier_model.to(DEVICE)

logger.info("Dang khoi tao YOLOv8n...")
yolo_model = YOLO(YOLO_PATH if os.path.exists(YOLO_PATH) else 'yolov8n.pt')

logger.info("Dang khoi tao EasyOCR...")
ocr_reader = easyocr.Reader(['vi', 'en'], gpu=torch.cuda.is_available())

# Transforms
img_transform = transforms.Compose([
    transforms.Resize((380, 380)),
    transforms.ToTensor(),
    transforms.Normalize([0.485, 0.456, 0.406], [0.229, 0.224, 0.225]),
])

# Heuristics & Crop configs
YOLO_CONF_THRESH   = 0.35
MIN_BOX_AREA_RATIO = 0.03
CENTER_CROP_RATIO  = 0.85
CROP_PADDING       = 0.08

# ── Bảng ánh xạ tri thức ngữ nghĩa từ 80 lớp COCO của YOLOv8 sang 12 nhóm rác ReTrack ──
# Cơ chế Multi-Model Knowledge Stacking (Late Fusion Ensemble)
YOLO_TO_RETRACK_PRIOR = {
    # 1. Chai lọ & đồ chứa (ưu tiên loại trừ giấy/bìa/vải/rác hữu cơ; giữ cân bằng giữa nhựa, lon kim loại và thủy tinh vì COCO không có lớp 'can' riêng)
    'bottle': {'plastic': 1.2, 'metal': 0.9, 'white-glass': 0.9, 'brown-glass': 0.9, 'green-glass': 0.9, 'cardboard': -3.5, 'paper': -3.5, 'clothes': -3.5, 'biological': -3.5, 'shoes': -3.5, 'trash': -2.0},
    'wine glass': {'white-glass': 2.2, 'green-glass': 1.5, 'brown-glass': 1.2, 'metal': 0.8, 'cardboard': -3.0, 'paper': -3.0, 'clothes': -3.0, 'shoes': -3.0},
    'cup': {'metal': 2.4, 'plastic': 1.8, 'paper': -2.0, 'cardboard': -3.0, 'clothes': -3.0, 'shoes': -3.0, 'biological': -3.0},
    'bowl': {'metal': 2.8, 'plastic': 1.4, 'white-glass': 0.8, 'paper': -3.0, 'cardboard': -2.5, 'clothes': -3.0, 'shoes': -3.0},
    'vase': {'white-glass': 2.5, 'brown-glass': 1.5, 'green-glass': 1.5, 'cardboard': -3.0, 'paper': -3.0, 'clothes': -3.0},

    # 2. Dụng cụ & kim loại
    'fork': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5, 'clothes': -2.5},
    'knife': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5, 'clothes': -2.5},
    'spoon': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5, 'clothes': -2.5},
    'scissors': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5, 'clothes': -2.5},
    'sink': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5},
    'stop sign': {'metal': 3.5, 'cardboard': -2.5, 'paper': -2.5},
    'bicycle': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5},
    'motorcycle': {'metal': 4.5, 'cardboard': -2.5, 'paper': -2.5},
    'microwave': {'metal': 3.0, 'battery': 1.5, 'paper': -2.5, 'cardboard': -2.5},
    'oven': {'metal': 3.0, 'paper': -2.5, 'cardboard': -2.5},
    'toaster': {'metal': 3.0, 'paper': -2.5, 'cardboard': -2.5},
    'refrigerator': {'metal': 3.0, 'paper': -2.5, 'cardboard': -2.5},

    # 3. Giấy & sách báo
    'book': {'paper': 4.5, 'cardboard': -1.5, 'plastic': -2.5, 'metal': -3.0, 'clothes': -2.5, 'biological': -2.5},

    # 4. Rác điện tử & pin
    'laptop': {'battery': 4.2, 'plastic': 1.2, 'metal': 1.5, 'paper': -3.5, 'cardboard': -3.5, 'clothes': -3.5, 'shoes': -3.5},
    'mouse': {'battery': 4.0, 'plastic': 1.8, 'cardboard': -3.5, 'paper': -3.5, 'clothes': -3.5, 'shoes': -3.5},
    'remote': {'battery': 4.0, 'plastic': 1.8, 'cardboard': -3.5, 'paper': -3.5, 'clothes': -3.5, 'shoes': -3.5},
    'keyboard': {'battery': 4.2, 'plastic': 1.8, 'cardboard': -3.5, 'paper': -3.5, 'clothes': -3.5, 'shoes': -3.5},
    'cell phone': {'battery': 4.2, 'plastic': 1.5, 'metal': 1.5, 'paper': -3.5, 'cardboard': -3.5, 'clothes': -3.5, 'shoes': -3.5},

    # 5. Vải vóc, trang phục
    'backpack': {'clothes': 4.0, 'cardboard': -2.0, 'metal': -2.5, 'paper': -2.5},
    'handbag': {'clothes': 4.0, 'cardboard': -2.0, 'metal': -2.5, 'paper': -2.5},
    'suitcase': {'clothes': 3.5, 'cardboard': -2.0},
    'tie': {'clothes': 4.0, 'cardboard': -2.5},
    'teddy bear': {'clothes': 4.0, 'cardboard': -2.5},

    # 6. Rác hữu cơ / Thức ăn thừa
    'banana': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'apple': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'sandwich': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'orange': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'broccoli': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'carrot': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'hot dog': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'pizza': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'donut': {'biological': 5.0, 'plastic': -2.5, 'paper': -2.5, 'metal': -2.5, 'cardboard': -2.5},
    'cake': {'biological': 3.5, 'cardboard': -2.0},
    'potted plant': {'biological': 3.5, 'plastic': 1.2, 'paper': -2.5},

    # 7. Đồ dùng nhựa & khác
    'toothbrush': {'plastic': 3.5, 'cardboard': -2.5, 'paper': -2.5},
    'frisbee': {'plastic': 3.5, 'cardboard': -2.5},
}


def _get_yolo_semantic_prior(cls_name: Optional[str], conf: float) -> np.ndarray:
    """Chuyển đổi dự đoán nhãn vật thể từ YOLO thành vector logit prior 12 chiều cho ReTrack."""
    prior = np.zeros(12, dtype=np.float32)
    if not cls_name or conf < YOLO_CONF_THRESH:
        return prior
    mapping = YOLO_TO_RETRACK_PRIOR.get(cls_name.lower())
    if not mapping:
        return prior
    for target_class, weight in mapping.items():
        if target_class in CLASS_IDX:
            prior[CLASS_IDX[target_class]] += weight * conf
        elif target_class == 'glass':
            for g in ['white-glass', 'brown-glass', 'green-glass']:
                prior[CLASS_IDX[g]] += (weight / 3.0) * conf
    return prior


def _apply_visual_heuristics(logits_np, crop_img, ocr_text='', yolo_cls=''):
    boost = np.zeros(12, dtype=np.float32)
    if crop_img is None or crop_img.size == 0:
        return boost

    # 1. Phân tích OCR nhận diện nhãn hiệu và từ khóa ngành phế liệu
    ocr_lower = ocr_text.lower().strip()
    if len(ocr_lower) > 2 and ocr_lower not in ['(khong co chu)', '(ocr loi)']:
        metal_phrases = [
            'tiger', 'heineken', 'bia', 'beer', 'saigon', 'sài gòn', 'hanoi', 'hà nội',
            '333', 'larue', 'budweiser', 'sapporo', 'huda', 'halida', 'bavaria', 'tuborg',
            'strongbow', 'somersby', 'chill', 'bivina', 'việt hà', 'coca', 'coke', 'pepsi',
            'sprite', 'fanta', 'redbull', 'red bull', 'bò húc', 'bò cụng', 'sting', 'mirinda',
            '7up', 'seven up', 'twister', 'compact', 'warrior', 'revive', 'dr thanh',
            'wake up', '247', 'number 1', 'number one', 'thums up', 'monster', 'rockstar',
            'pocari', 'soda', 'tonic', 'highlands', 'birdy', 'nescafe', 'ông thọ', 'ngôi sao',
            'phương nam', 'cô gái hà lan', 'cá hộp', 'thịt hộp', 'heo 2 lát', 'pate',
            '330ml', '330 ml', '250ml', '250 ml', '320ml', '355ml', '500ml', 'alc', '% vol',
            '%vol', 'độ cồn', 'lon nhôm', 'vỏ lon', 'nắp khoen', 'nắp giật', 'bật nắp', 'lon bia',
            'lon nước', 'aluminum', 'aluminium'
        ]
        carton_kws = ['shopee', 'lazada', 'tiki', 'giaohang', 'ghn', 'viettelpost', 'j&t', 'carton', 'box']
        battery_kws = ['panasonic', 'pin', 'alkaline', 'battery', 'dry cell', 'accumulator', 'mah', '1.5v', '12v', 'lion', 'li-ion']
        plastic_brand_kws = ['aquafina', 'lavie', 'la vie', 'dasani', 'vĩnh hảo', 'vinh hao', 'revive', 'dầu ăn', 'cooking oil', 'cái lân', 'neptune', 'simply']
        plastic_kws = plastic_brand_kws + ['pet', 'hdpe']

        has_plastic_brand = any(kw in ocr_lower for kw in plastic_brand_kws)

        # Đồ kim loại & vỏ lon (loại trừ các từ lừa như hợp đồng, cộng đồng, đồng hồ, hoặc chai nước nhựa như Aquafina 500ml)
        clean_ocr_metal = re.sub(
            r'\b(hợp đồng|hop dong|cộng đồng|cong dong|đồng hồ|dong ho|đồng nai|dong nai|đồng tháp|dong thap)\b',
            '', ocr_lower
        )
        has_metal = (not has_plastic_brand) and any(p in clean_ocr_metal for p in metal_phrases)
        if not has_metal and not has_plastic_brand:
            words = re.findall(r'\b(nhôm|nhom|thiếc|thiec|inox|sắt vụn|sat vun|đồng đỏ|dong do|đồng vàng|dong vang|vỏ lon|vo lon|lon)\b', clean_ocr_metal)
            has_metal = len(words) > 0

        if has_metal:
            boost[CLASS_IDX['metal']] += 3.5
            boost[CLASS_IDX['paper']] -= 3.0
            boost[CLASS_IDX['cardboard']] -= 2.0

        # Thùng bìa carton
        for kw in carton_kws:
            if kw in ocr_lower:
                boost[CLASS_IDX['cardboard']] += 2.0
                break

        # Pin & ắc quy
        for kw in battery_kws:
            if kw in ocr_lower:
                boost[CLASS_IDX['battery']] += 2.5
                break

        # Đồ nhựa: nếu đọc trúng thương hiệu chai/can nhựa chắc chắn thì cộng mạnh và trừ điểm thủy tinh trong suốt
        if has_plastic_brand:
            boost[CLASS_IDX['plastic']] += 4.2
            boost[CLASS_IDX['white-glass']] -= 2.5
            boost[CLASS_IDX['green-glass']] -= 2.0
            boost[CLASS_IDX['brown-glass']] -= 2.0
        elif any(kw in ocr_lower for kw in plastic_kws):
            boost[CLASS_IDX['plastic']] += 2.0
            boost[CLASS_IDX['white-glass']] -= 1.0

        # Giấy báo, sách vở (Bộ lọc làm sạch nghiêm ngặt: loại trừ 'tập đoàn', 'thông báo', 'cảnh báo', 'bảo quản')
        clean_ocr_paper = re.sub(
            r'\b(tập đoàn|tap doan|tập trung|tap trung|thu tập|thông báo|thong bao|cảnh báo|canh bao|báo cáo|bao cao|danh sách|danh sach|bảo quản|bao quan|phòng ngừa|phong ngua)\b',
            '', ocr_lower
        )
        strict_paper_phrases = [
            'sách giáo khoa', 'sách vở', 'tập vở', 'vở viết', 'vở bài tập', 'vở học sinh', 'tờ báo',
            'báo chí', 'báo tuổi trẻ', 'báo thanh niên', 'báo nhân dân', 'báo lao động', 'tạp chí',
            'giấy photo', 'giấy in', 'giấy a4', 'a4 70gsm', 'a4 80gsm', 'hóa đơn', 'chứng từ',
            'tài liệu', 'hồ sơ', 'photocopy', 'in ấn', 'nhà xuất bản', 'nxb giáo dục', 'trang sách'
        ]
        has_paper = any(p in clean_ocr_paper for p in strict_paper_phrases)
        if not has_paper:
            words = re.findall(r'\b(sách|vở|tạp chí|document|paper)\b', clean_ocr_paper)
            has_paper = len(words) > 0

        if has_paper and not has_metal:
            boost[CLASS_IDX['paper']] += 2.5
            boost[CLASS_IDX['metal']] -= 2.0

    # 2. Phân tích quang học bề mặt & màu sắc (Specular Glint & HSV Colorimetry)
    hsv = cv2.cvtColor(crop_img, cv2.COLOR_RGB2HSV).astype(np.float32)
    h_ch, s_ch, v_ch = hsv[:, :, 0], hsv[:, :, 1], hsv[:, :, 2]
    mean_s = float(s_ch.mean() / 255.0)

    # Tỷ lệ điểm sáng phản xạ quang học kim loại (Specular Highlights: v > 220, s < 50)
    specular_ratio = float(((v_ch > 220) & (s_ch < 50)).mean())
    std_v = float(v_ch.std())

    # Lon nước ngọt / bia màu vàng kim (Red Bull, Bia Sài Gòn Special): chỉ áp dụng cho đồ uống/vật đơn lẻ, tránh nhầm thùng nhựa màu vàng
    gold_can_ratio = float(((h_ch >= 16) & (h_ch <= 38) & (s_ch > 80) & (v_ch > 185)).mean())
    if yolo_cls in ('', 'cup', 'bottle') and gold_can_ratio > 0.15 and specular_ratio > 0.04:
        boost[CLASS_IDX['metal']] += 2.8
        boost[CLASS_IDX['paper']] -= 2.5
        boost[CLASS_IDX['cardboard']] -= 2.0

    # Lon nước giải khát màu đỏ tươi (Coca-Cola, Sting): không áp dụng lên chai ('bottle') có nhãn đỏ để tránh nhầm chai nhựa PET thành lon kim loại
    red_can_ratio = float((((h_ch <= 12) | (h_ch >= 168)) & (s_ch > 100) & (v_ch > 120)).mean())
    if yolo_cls != 'bottle' and red_can_ratio > 0.20 and (specular_ratio > 0.04 or std_v > 50):
        boost[CLASS_IDX['metal']] += 2.8
        boost[CLASS_IDX['paper']] -= 2.5

    # Ánh kim bạc không màu (inox, nhôm, nồi chảo, vỏ lon bạc): độ bão hòa màu thấp + điểm lóa phản xạ cao
    if specular_ratio > 0.05 and mean_s < 0.22:
        if yolo_cls in ('bowl', 'cup', 'spoon', 'fork', 'knife', 'scissors', 'sink'):
            boost[CLASS_IDX['metal']] += 2.6
            boost[CLASS_IDX['white-glass']] -= 1.8
        elif yolo_cls in ('bottle', 'wine glass') and logits_np[CLASS_IDX['metal']] > logits_np[CLASS_IDX['white-glass']] - 0.85:
            boost[CLASS_IDX['metal']] += 2.2
            boost[CLASS_IDX['white-glass']] -= 1.5

    # Thùng carton màu nâu tự nhiên (không có ánh kim loại)
    brown_ratio = float(((h_ch >= 8) & (h_ch <= 26) & (s_ch > 60) & (v_ch > 70) & (v_ch < 205)).mean())
    if brown_ratio > 0.35 and mean_s > 0.25 and specular_ratio < 0.05:
        boost[CLASS_IDX['cardboard']] += 1.2

    # Thủy tinh xanh lá (Heineken, bia chai xanh) - không ghi đè nếu là cốc/lon ('cup') hoặc nếu EfficientNet nghiêng về nhựa PET xanh (7Up/Sprite)
    green_ratio = float(((h_ch >= 35) & (h_ch <= 85) & (s_ch > 50)).mean())
    if (
        green_ratio > 0.20
        and yolo_cls != 'cup'
        and logits_np[CLASS_IDX['plastic']] < logits_np[CLASS_IDX['green-glass']] + 0.8
    ):
        boost[CLASS_IDX['green-glass']] += 1.5

    return boost


def _pick_best_box(boxes, img_h, img_w):
    best_box = None
    best_score = -1.0
    best_cls_name = None
    best_conf = 0.0
    img_area = img_h * img_w
    for box in boxes:
        conf = float(box.conf[0])
        if conf < YOLO_CONF_THRESH:
            continue
        bx1, by1, bx2, by2 = map(int, box.xyxy[0])
        cls_id = int(box.cls[0])
        cls_name = yolo_model.names.get(cls_id, "")
        area_ratio = max((bx2 - bx1) * (by2 - by1), 1) / img_area
        if area_ratio < MIN_BOX_AREA_RATIO:
            continue
        score = conf * 0.6 + area_ratio * 0.4
        if score > best_score:
            best_score = score
            best_box = (bx1, by1, bx2, by2)
            best_cls_name = cls_name
            best_conf = conf
    return best_box, best_cls_name, best_conf


def _padded_crop(image, x1, y1, x2, y2, pad=CROP_PADDING):
    ih, iw = image.shape[:2]
    pw = int((x2 - x1) * pad)
    ph = int((y2 - y1) * pad)
    return image[max(0, y1 - ph):min(ih, y2 + ph), max(0, x1 - pw):min(iw, x2 + pw)]


def _center_crop_coords(ih, iw, ratio=CENTER_CROP_RATIO):
    mh = int(ih * (1 - ratio) / 2)
    mw = int(iw * (1 - ratio) / 2)
    return mw, mh, iw - mw, ih - mh


# ── 3. FastAPI App & Routes ──
app = FastAPI(
    title="ReTrack AI Garbage Classification Service",
    description="Thị giác máy tính nhận diện 12 loại phế liệu / rác thải cho người bán (Seller)",
    version="1.0.0",
)

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

COUNCIL_DEMO_DIR = os.path.abspath(os.path.join(BASE_DIR, '..', '..', 'DEMO_TEST_IMAGES_COUNCIL'))
if os.path.exists(COUNCIL_DEMO_DIR):
    app.mount("/demo-images", StaticFiles(directory=COUNCIL_DEMO_DIR), name="demo-images")
    logger.info(f"Mounted Council Demo Images at /demo-images from {COUNCIL_DEMO_DIR}")


class ClassifyBase64Request(BaseModel):
    image_base64: str
    mode: Optional[str] = "single"


@app.get("/api/ai/health")
def health_check():
    return {
        "status": "healthy",
        "service": "ReTrack AI Computer Vision",
        "production_model": "Multi-Model Knowledge Stacking (EfficientNet-B4 + YOLOv8 + EasyOCR)",
        "fusion_mode": "Late Fusion / Logit Stacking Ensemble",
        "yolo_model": os.path.basename(YOLO_PATH),
        "classifier_model": os.path.basename(WEIGHTS_PATH),
        "classes_count": len(CLASSES),
        "device": "cuda" if torch.cuda.is_available() else "cpu",
        "custom_trained_model": custom_model_meta or {
            "status": "not_mounted",
            "file": "weights.pt",
            "note": "Custom ViT-DETR Checkpoint tracked via Git LFS in repository"
        }
    }


@app.get("/api/ai/custom-model")
def get_custom_model_info():
    """Trả về chi tiết kiến trúc mô hình tự train Vision Transformer + Group DETR (weights.pt) phục vụ báo cáo Hội đồng"""
    if not custom_model_meta:
        raise HTTPException(
            status_code=404,
            detail="Custom model weights.pt chưa được nạp hoặc không tìm thấy file."
        )
    return {
        "success": True,
        "custom_model": custom_model_meta
    }


@app.get("/api/ai/classes")
def get_classes():
    items = []
    for c in CLASSES:
        meta = METADATA.get(c, {})
        items.append({
            "key": c,
            "name_vi": meta.get("name_vi", c),
            "material_type": meta.get("material_type", "OTHER"),
            "is_recyclable": meta.get("is_recyclable", True),
            "icon": meta.get("icon", "category"),
            "price_range": meta.get("price_range", ""),
            "tip": meta.get("tip", ""),
        })
    return {"classes": items}


def _to_ascii_no_accent(text: str) -> str:
    """Chuyển chuỗi tiếng Việt có dấu sang không dấu (ASCII) để OpenCV cv2.putText không bị lỗi font '???'."""
    if not text:
        return ""
    text = text.replace("đ", "d").replace("Đ", "D")
    normalized = unicodedata.normalize("NFKD", text)
    ascii_str = "".join(c for c in normalized if not unicodedata.combining(c))
    return ascii_str.encode("ascii", "ignore").decode("ascii")


def _run_classification(image_np_rgb: np.ndarray):
    ih, iw = image_np_rgb.shape[:2]
    annotated = image_np_rgb.copy()

    # 1. YOLO Detection & Semantic Prior Extraction
    yolo_res = yolo_model(image_np_rgb, verbose=False)
    best_box = None
    detected_yolo_class = None
    yolo_conf = 0.0
    if yolo_res and len(yolo_res[0].boxes) > 0:
        best_box, detected_yolo_class, yolo_conf = _pick_best_box(yolo_res[0].boxes, ih, iw)

    if best_box is not None:
        x1, y1, x2, y2 = best_box
        crop_img = _padded_crop(image_np_rgb, x1, y1, x2, y2)
        box_status = f"YOLO: {detected_yolo_class}" if detected_yolo_class else "YOLO"
        color = (0, 220, 80)
        ocr_crop = _padded_crop(image_np_rgb, x1, y1, x2, y2, pad=0.15)
    else:
        x1, y1, x2, y2 = 0, 0, iw, ih
        crop_img = image_np_rgb
        box_status = "FULL"
        color = (255, 200, 0)
        ocr_crop = image_np_rgb

    # 2. EasyOCR on Crop
    try:
        ocr_res = ocr_reader.readtext(ocr_crop, detail=1, paragraph=False, text_threshold=0.6, low_text=0.3)
        ocr_texts = [t for (_, t, c) in ocr_res if c >= 0.3]
        ocr_text = " | ".join(ocr_texts) if ocr_texts else ""
    except Exception as e:
        logger.warning(f"OCR warning: {e}")
        ocr_text = ""

    # 3. EfficientNet-B4 Material Classification
    pil_crop = Image.fromarray(crop_img).convert('RGB')
    tensor = img_transform(pil_crop).unsqueeze(0).to(DEVICE)

    with torch.no_grad():
        raw_logits = classifier_model(tensor)
        logits_np = raw_logits[0].cpu().numpy()

    raw_eff_idx = int(logits_np.argmax())
    raw_eff_class = CLASSES[raw_eff_idx]

    # 4. Multi-Model Knowledge Stacking (Ensemble Late Fusion)
    # Tri thức 1: Phân loại chất liệu & vân bề mặt từ EfficientNet-B4 (logits_np)
    # Tri thức 2: Định danh hình thái & ngữ nghĩa đồ vật từ YOLOv8 (yolo_prior)
    # Tri thức 3: Thị giác máy tính truyền thống (HSV, Texture STD) & OCR Text (boost)
    yolo_prior = _get_yolo_semantic_prior(detected_yolo_class, yolo_conf)
    boost = _apply_visual_heuristics(logits_np, crop_img, ocr_text, yolo_cls=detected_yolo_class or '')

    # Chồng kiến thức (Logit Stacking)
    adj_logits = torch.tensor(logits_np + yolo_prior + boost)
    probs = torch.softmax(adj_logits, dim=0)

    pred_idx = probs.argmax().item()
    best_class = CLASSES[pred_idx]
    best_prob = float(probs[pred_idx]) * 100.0

    # Top 5
    top_indices = torch.topk(probs, k=min(5, len(CLASSES))).indices.tolist()
    top_predictions = []
    for idx in top_indices:
        c_name = CLASSES[idx]
        c_meta = METADATA.get(c_name, {})
        top_predictions.append({
            "class_key": c_name,
            "name_vi": c_meta.get("name_vi", c_name),
            "confidence": round(float(probs[idx]) * 100.0, 1),
            "material_type": c_meta.get("material_type", "OTHER"),
            "is_recyclable": c_meta.get("is_recyclable", True),
            "icon": c_meta.get("icon", "category"),
            "unit": c_meta.get("unit", "kg"),
            "price_range": c_meta.get("price_range", "Đang cập nhật"),
            "recycling_tip": c_meta.get("tip", ""),
            "suggested_description": c_meta.get("suggested_desc", ""),
        })

    # Annotate image (dùng chữ không dấu ASCII để OpenCV render sắc nét, không lỗi font '???')
    cv2.rectangle(annotated, (x1, y1), (x2, y2), color, 3)
    meta = METADATA.get(best_class, {})
    raw_name = meta.get('name_vi', best_class).split('/')[0].strip()
    clean_name = _to_ascii_no_accent(raw_name)
    clean_status = _to_ascii_no_accent(box_status)
    label = f"{clean_name} {best_prob:.1f}% [{clean_status}]"
    font_scale = 0.65
    thickness = 2
    (tw, th), _ = cv2.getTextSize(label, cv2.FONT_HERSHEY_SIMPLEX, font_scale, thickness)
    if tw > iw - 12 and iw > 60:
        font_scale = max(0.42, font_scale * ((iw - 12) / float(tw)))
        thickness = 1 if font_scale < 0.52 else 2
        (tw, th), _ = cv2.getTextSize(label, cv2.FONT_HERSHEY_SIMPLEX, font_scale, thickness)
    bx = max(0, min(x1, max(0, iw - tw - 8)))
    ty = max(y1 - 10, th + 10)
    cv2.rectangle(annotated, (bx, ty - th - 6), (min(iw - 1, bx + tw + 6), ty + 4), (20, 20, 20), -1)
    cv2.putText(annotated, label, (bx + 3, ty), cv2.FONT_HERSHEY_SIMPLEX, font_scale, color, thickness, cv2.LINE_AA)

    # Convert annotated to Base64
    annotated_bgr = cv2.cvtColor(annotated, cv2.COLOR_RGB2BGR)
    _, buffer = cv2.imencode('.jpg', annotated_bgr, [int(cv2.IMWRITE_JPEG_QUALITY), 88])
    annotated_b64 = "data:image/jpeg;base64," + base64.b64encode(buffer).decode('utf-8')

    return {
        "success": True,
        "primary_class": best_class,
        "name_vi": meta.get("name_vi", best_class),
        "material_type": meta.get("material_type", "OTHER"),
        "is_recyclable": meta.get("is_recyclable", True),
        "confidence": round(best_prob, 1),
        "box_status": box_status,
        "bounding_box": {
            "x1": int(x1),
            "y1": int(y1),
            "x2": int(x2),
            "y2": int(y2),
            "width": int(x2 - x1),
            "height": int(y2 - y1),
            "image_width": int(iw),
            "image_height": int(ih),
        },
        "ocr_text": ocr_text,
        "icon": meta.get("icon", "category"),
        "unit": meta.get("unit", "kg"),
        "price_range": meta.get("price_range", "Đang cập nhật"),
        "recycling_tip": meta.get("tip", ""),
        "suggested_description": meta.get("suggested_desc", ""),
        "top_predictions": top_predictions,
        "annotated_image": annotated_b64,
        "ensemble_details": {
            "fusion_mode": "MULTI_MODEL_KNOWLEDGE_STACKING",
            "yolo_detected_class": detected_yolo_class,
            "yolo_confidence": round(yolo_conf * 100.0, 1) if yolo_conf > 0 else 0.0,
            "efficientnet_raw_class": raw_eff_class,
            "models_combined": [
                "YOLOv8n (Object & Shape Prior)",
                "EfficientNet-B4 (Material & Texture)",
                "Visual Heuristics & EasyOCR",
            ],
        },
    }


YOLO_TO_RETRACK_PRIMARY = {
    'bottle': 'plastic',
    'wine glass': 'white-glass',
    'cup': 'metal',
    'bowl': 'plastic',
    'vase': 'white-glass',
    'fork': 'metal',
    'knife': 'metal',
    'spoon': 'metal',
    'scissors': 'metal',
    'book': 'paper',
    'laptop': 'battery',
    'backpack': 'clothes',
    'handbag': 'clothes',
    'suitcase': 'clothes',
    'banana': 'biological',
    'apple': 'biological',
    'sandwich': 'biological',
    'orange': 'biological',
    'toothbrush': 'plastic',
}

BOX_COLORS = ['#10b981', '#3b82f6', '#f59e0b', '#8b5cf6', '#ec4899', '#06b6d4']


NON_WASTE_COCO_CLASSES = {
    'person', 'car', 'truck', 'bus', 'train', 'boat', 'airplane', 'bicycle', 'motorcycle',
    'traffic light', 'fire hydrant', 'parking meter', 'bench',
    'bird', 'cat', 'dog', 'horse', 'sheep', 'cow', 'elephant', 'bear', 'zebra', 'giraffe',
    'chair', 'couch', 'bed', 'dining table', 'toilet', 'tv', 'potted plant',
    'refrigerator', 'oven', 'microwave', 'toaster', 'sink',
}

FOOD_COCO_CLASSES = {
    'banana', 'apple', 'sandwich', 'orange', 'broccoli', 'carrot', 'hot dog', 'pizza', 'donut', 'cake',
}


def _suppress_contained_boxes(raw_boxes, img_area=1):
    """Loại bỏ thùng chứa bao trùm nhiều vật thể bên trong và các khung con lọt lòng (>65% diện tích) để không cắt đôi 1 vật thể."""
    if len(raw_boxes) >= 3 and img_area > 1:
        non_container = []
        for b in raw_boxes:
            area_ratio = b['area'] / img_area
            if area_ratio > 0.32:
                if b['yolo_cls'] in ('suitcase', 'handbag', 'backpack') and b['yolo_conf'] < 0.42:
                    continue
                bx1, by1, bx2, by2 = b['box']
                enclosed = 0
                for other in raw_boxes:
                    if other is b or other['area'] >= b['area']:
                        continue
                    ox1, oy1, ox2, oy2 = other['box']
                    ix1, iy1 = max(bx1, ox1), max(by1, oy1)
                    ix2, iy2 = min(bx2, ox2), min(by2, oy2)
                    if ix2 > ix1 and iy2 > iy1:
                        if ((ix2 - ix1) * (iy2 - iy1)) / max(other['area'], 1) > 0.45:
                            enclosed += 1
                if area_ratio > 0.42 and enclosed >= 2:
                    continue
            non_container.append(b)
        if len(non_container) >= 2:
            raw_boxes = non_container

    sorted_b = sorted(raw_boxes, key=lambda b: b['yolo_conf'] * (b['area'] ** 0.25), reverse=True)
    kept = []
    for cand in sorted_b:
        cx1, cy1, cx2, cy2 = cand['box']
        is_nested = False
        for k in kept:
            kx1, ky1, kx2, ky2 = k['box']
            ix1, iy1 = max(cx1, kx1), max(cy1, ky1)
            ix2, iy2 = min(cx2, kx2), min(cy2, ky2)
            if ix2 > ix1 and iy2 > iy1:
                inter = (ix2 - ix1) * (iy2 - iy1)
                min_area = min(cand['area'], k['area'])
                if min_area > 0 and (inter / min_area) > 0.65:
                    is_nested = True
                    break
        if not is_nested:
            kept.append(cand)
    return kept


def _detect_mixed_candidates(image_bgr, regions):
    ih, iw = image_bgr.shape[:2]
    crops = [np.ascontiguousarray(image_bgr[y1:y2, x1:x2]) for x1, y1, x2, y2 in regions]
    results = yolo_model(crops, imgsz=960, conf=0.18, iou=0.45, agnostic_nms=True, verbose=False)
    candidates = []
    for (x1, y1, x2, y2), result in zip(regions, results):
        width, height = x2 - x1, y2 - y1
        for box in result.boxes:
            conf = float(box.conf[0])
            cls_name = yolo_model.names.get(int(box.cls[0]), "").lower()
            if cls_name in NON_WASTE_COCO_CLASSES:
                continue
            if cls_name in FOOD_COCO_CLASSES and conf < 0.45:
                continue
            if cls_name not in YOLO_TO_RETRACK_PRIOR and cls_name not in CLASS_IDX and conf < 0.50:
                continue

            bx1, by1, bx2, by2 = map(int, box.xyxy[0])
            bx1, by1 = max(0, bx1), max(0, by1)
            bx2, by2 = min(width, bx2), min(height, by2)
            if min(bx2 - bx1, by2 - by1) < 12:
                continue
            area = (bx2 - bx1) * (by2 - by1)
            if not 0.001 <= area / (ih * iw) <= 0.92:
                continue
            # Bỏ vật thể bị cắt bởi biên trong của ô. Ô chồng lấn hoặc ảnh gốc có thể thấy đủ vật thể.
            if ((x1 > 0 and bx1 <= 3) or (y1 > 0 and by1 <= 3)
                    or (x2 < iw and bx2 >= width - 3) or (y2 < ih and by2 >= height - 3)):
                continue
            candidates.append({
                'box': (x1 + bx1, y1 + by1, x1 + bx2, y1 + by2),
                'yolo_cls': cls_name,
                'yolo_conf': conf,
                'area': area,
            })
    return candidates


MIXED_MATERIAL_PROMPTS = (
    'a clear plastic water bottle', 'a crushed plastic beverage bottle', 'a colored plastic bottle',
    'a metal beer can', 'an aluminum soda can', 'a crushed aluminum can',
    'a glass drink bottle', 'a cardboard carton', 'a plastic sack', 'a shoe', 'a person',
)
MIXED_MATERIAL_LABELS = ('plastic',) * 3 + ('metal',) * 3
MIXED_MATERIAL_THRESHOLDS = {'plastic': 0.33, 'metal': 0.40}


@lru_cache(maxsize=1)
def _load_mixed_material_detector():
    # Làm việc ngoại tuyến với mô hình tùy chọn. Chỉ Multi Scan nạp trọng số này.
    model_dir = os.environ.get('RETRACK_MULTI_OWLV2_PATH') or os.path.join(BASE_DIR, 'models', 'multiscan-owlv2')
    if not os.path.isfile(os.path.join(model_dir, 'model.safetensors')):
        return None
    try:
        from transformers import Owlv2ForObjectDetection, Owlv2Processor
        processor = Owlv2Processor.from_pretrained(model_dir, local_files_only=True)
        detector = Owlv2ForObjectDetection.from_pretrained(
            model_dir, local_files_only=True, use_safetensors=True,
        ).eval().to(DEVICE)
    except (ImportError, OSError, RuntimeError, ValueError) as error:
        logger.warning("Không nạp được OWLv2 cho Multi Scan: %s", error)
        return None
    return processor, detector


def _merge_mixed_material_boxes(candidates):
    ordered = sorted(candidates, key=lambda item: item['conf'] * item['objectness'], reverse=True)
    boxes = np.asarray([item['box'] for item in ordered], dtype=np.float32)
    areas = np.asarray([item['area'] for item in ordered], dtype=np.float32)
    remaining = np.arange(len(ordered))
    kept = []
    while remaining.size:
        best, remaining = remaining[0], remaining[1:]
        kept.append(ordered[best])
        top_left = np.maximum(boxes[best, :2], boxes[remaining, :2])
        bottom_right = np.minimum(boxes[best, 2:], boxes[remaining, 2:])
        intersection = np.prod(np.maximum(0, bottom_right - top_left), axis=1)
        smaller = np.minimum(areas[best], areas[remaining])
        larger = np.maximum(areas[best], areas[remaining])
        overlap = intersection / (areas[best] + areas[remaining] - intersection)
        nested = (intersection / smaller > 0.85) & (larger < 2.7 * smaller)
        remaining = remaining[(overlap <= 0.38) & ~nested]
    return kept


def _detect_mixed_materials(image_rgb):
    detector_bundle = _load_mixed_material_detector()
    if detector_bundle is None:
        return []
    processor, detector = detector_bundle
    height, width = image_rgb.shape[:2]
    use_tiles = min(width, height) >= 480
    thresholds = MIXED_MATERIAL_THRESHOLDS if use_tiles else {'plastic': 0.38, 'metal': 0.50}
    regions = [(0, 0, width, height, 512 if use_tiles else 640)]
    if use_tiles:
        # Chồng lấn hai chiều để thấy trọn vật thể nằm trên đường chia ô.
        tile_w, tile_h = round(width * 0.44), round(height * 0.44)
        regions.extend(
            (x, y, x + tile_w, y + tile_h, 416)
            for y in (0, (height - tile_h) // 2, height - tile_h)
            for x in (0, (width - tile_w) // 2, width - tile_w)
        )

    candidates = []
    min_threshold = min(thresholds.values())
    with torch.inference_mode():
        for left, top, right, bottom, size in regions:
            image = Image.fromarray(image_rgb[top:bottom, left:right])
            inputs = processor(
                text=[list(MIXED_MATERIAL_PROMPTS)], images=image,
                size={'height': size, 'width': size}, return_tensors='pt',
            ).to(DEVICE)
            outputs = detector(**inputs, interpolate_pos_encoding=True)
            group_scores = torch.stack([
                outputs.logits[..., :3].amax(dim=-1),
                outputs.logits[..., 3:6].amax(dim=-1),
                outputs.logits[..., 6:].amax(dim=-1),
            ], dim=-1).sigmoid()
            leaders = group_scores.topk(2, dim=-1).values
            objectness = outputs.objectness_logits.sigmoid()
            supported = (leaders[..., 0] - leaders[..., 1] >= 0.025) & (objectness >= 0.28)
            outputs.logits = outputs.logits.masked_fill(~supported.unsqueeze(-1), -torch.inf)
            result = processor.image_processor.post_process_object_detection(
                outputs, threshold=min_threshold, target_sizes=[(image.height, image.width)],
            )[0]
            kept_objectness = objectness[supported & (leaders[..., 0] > min_threshold)]
            for coords, confidence, label, object_score in zip(
                result['boxes'].tolist(), result['scores'].tolist(),
                result['labels'].tolist(), kept_objectness.tolist(),
            ):
                # Các prompt nền giúp phân biệt chai thủy tinh, túi và người với chai/lon.
                if label >= len(MIXED_MATERIAL_LABELS):
                    continue
                key = MIXED_MATERIAL_LABELS[label]
                if confidence < thresholds[key]:
                    continue
                x1, y1, x2, y2 = map(round, coords)
                if ((left > 0 and x1 < 3) or (right < width and x2 > image.width - 3)
                        or (top > 0 and y1 < 3) or (bottom < height and y2 > image.height - 3)):
                    continue
                x1, y1 = max(0, x1), max(0, y1)
                x2, y2 = min(image.width, x2), min(image.height, y2)
                if min(x2 - x1, y2 - y1) < 9:
                    continue
                area = (x2 - x1) * (y2 - y1)
                if area > width * height * 0.18:
                    continue
                candidates.append({
                    'box': (x1 + left, y1 + top, x2 + left, y2 + top),
                    'retrack_cls': key,
                    'conf': confidence,
                    'objectness': object_score,
                    'area': area,
                })
    return _merge_mixed_material_boxes(candidates) if candidates else []


def _run_mixed_classification(image_np_rgb: np.ndarray):
    ih, iw = image_np_rgb.shape[:2]
    # Ultralytics nhận NumPy ở BGR. EfficientNet vẫn nhận vùng ảnh ở RGB.
    image_bgr = np.ascontiguousarray(image_np_rgb[:, :, ::-1])
    candidates = _detect_mixed_candidates(image_bgr, [(0, 0, iw, ih)])
    filtered = _suppress_contained_boxes(candidates, img_area=ih * iw)
    if len(filtered) < 4 and min(ih, iw) >= 480:
        tile_w, tile_h = round(iw * 0.62), round(ih * 0.62)
        regions = [(x, y, x + tile_w, y + tile_h)
                   for y in (0, ih - tile_h) for x in (0, iw - tile_w)]
        candidates.extend(_detect_mixed_candidates(image_bgr, regions))
        filtered = _suppress_contained_boxes(candidates, img_area=ih * iw)

    detected_boxes = []
    # Giới hạn số vùng và xử lý theo lô để dự báo giữ thời gian phản hồi ổn định.
    filtered = filtered[:24]
    with torch.inference_mode():
        for start in range(0, len(filtered), 8):
            batch = filtered[start:start + 8]
            crops = [_padded_crop(image_np_rgb, *cand['box'], pad=0.06) for cand in batch]
            tensors = torch.stack([img_transform(Image.fromarray(crop)) for crop in crops]).to(DEVICE)
            for cand, crop, logits in zip(batch, crops, classifier_model(tensors).cpu().numpy()):
                cls_name, conf = cand['yolo_cls'], cand['yolo_conf']
                prior = _get_yolo_semantic_prior(cls_name, conf)
                boost = _apply_visual_heuristics(logits, crop, '', yolo_cls=cls_name)
                probs = torch.softmax(torch.from_numpy(logits + prior + boost), dim=0)
                scores, indices = torch.topk(probs, 2)
                best_conf = float(scores[0])
                if best_conf < 0.30 or best_conf - float(scores[1]) < 0.06:
                    continue
                detected_boxes.append({
                    **cand,
                    'retrack_cls': CLASSES[int(indices[0])],
                    'conf': best_conf,
                })

    material_boxes = []
    if min(ih, iw) >= 320:
        try:
            material_boxes = _detect_mixed_materials(image_np_rgb)
        except (RuntimeError, ValueError):
            logger.warning("OWLv2 không xử lý được ảnh Multi Scan, dùng kết quả YOLO/EfficientNet.", exc_info=True)
    if material_boxes:
        # Với vật thể xuất hiện ở cả hai mô hình, dùng nhãn trực tiếp từ detector chai/lon.
        if len(material_boxes) >= 6:
            detected_boxes = [item for item in detected_boxes if item['conf'] >= 0.70]
        combined = material_boxes + detected_boxes
        coordinates = torch.tensor([item['box'] for item in combined], dtype=torch.float32)
        scores = torch.tensor([item['conf'] + (1 if i < len(material_boxes) else 0)
                               for i, item in enumerate(combined)])
        detected_boxes = [combined[i] for i in nms(coordinates, scores, 0.45).tolist()]

    has_multiple = len(detected_boxes) >= 2
    total_area = sum(b['area'] for b in detected_boxes)

    detected_objects = []
    for i, b in enumerate(detected_boxes):
        bx1, by1, bx2, by2 = b['box']
        meta = METADATA.get(b['retrack_cls'], {})
        color = BOX_COLORS[i % len(BOX_COLORS)]
        vis_pct = round((b['area'] / total_area) * 100.0, 1) if total_area > 0 else 0.0

        detected_objects.append({
            'id': f"box_{b['retrack_cls']}_{i+1:02d}",
            'class_key': b['retrack_cls'],
            'name_vi': meta.get('name_vi', b['retrack_cls']),
            'material_type': meta.get('material_type', 'OTHER'),
            'confidence': round(b['conf'] * 100.0, 1),
            'visual_area_percent': vis_pct,
            'physical_weight_percent': 0.0,
            'estimated_share_percent': 0.0,
            'color': color,
            'is_recyclable': meta.get('is_recyclable', True),
            'price_range': meta.get('price_range', ''),
            'bounding_box': {
                'x1': bx1,
                'y1': by1,
                'x2': bx2,
                'y2': by2,
                'width': bx2 - bx1,
                'height': by2 - by1,
                'image_width': iw,
                'image_height': ih,
            }
        })

    real_avg_conf = round(sum(o['confidence'] for o in detected_objects) / max(len(detected_objects), 1), 1)
    bounds = None
    if detected_objects:
        x1 = min(b['box'][0] for b in detected_boxes)
        y1 = min(b['box'][1] for b in detected_boxes)
        x2 = max(b['box'][2] for b in detected_boxes)
        y2 = max(b['box'][3] for b in detected_boxes)
        bounds = {"x1": x1, "y1": y1, "x2": x2, "y2": y2, "width": x2 - x1,
                  "height": y2 - y1, "image_width": iw, "image_height": ih}

    return {
        "success": True,
        "scan_mode": "mixed_pile",
        "primary_class": "mixed_pile",
        "name_vi": "Đống phế liệu hỗn hợp đa vật thể",
        "material_type": "MIXED",
        "is_recyclable": any(obj['is_recyclable'] for obj in detected_objects),
        "confidence": real_avg_conf,
        "box_status": f"{'OWLv2 + YOLO' if material_boxes else 'YOLO'}: {len(detected_objects)} Objects Detected",
        "mixed_scan_status": "review_required" if has_multiple else "insufficient_evidence",
        "bounding_box": bounds,
        "icon": "layers",
        "unit": "kg",
        "price_range": "",
        "recycling_tip": "Kiểm tra vật liệu và bổ sung vật thể bị che. Khối lượng thực tế được xác định khi cân.",
        "suggested_description": "",
        "top_predictions": [],
        "detected_objects": detected_objects,
        "mixed_summary": (
            "Kiểm tra các vật thể AI gợi ý trước khi dùng để tạo đơn." if has_multiple
            else "AI chưa nhận diện đủ vật thể. Hãy chụp gần hơn hoặc tự chọn vật liệu."
        ),
        "annotated_image": "",
        "ensemble_details": {
            "fusion_mode": "MIXED_OBJECT_DETECTION_AND_CLASSIFICATION",
            "models_combined": [
                "YOLOv8n Multi-Object Detection (Instance Localization)",
                "EfficientNet-B4 & Visual Heuristics"
            ]
        }
    }


@app.post("/api/ai/classify")
async def classify_file(file: UploadFile = File(...), mode: Optional[str] = "single"):
    try:
        contents = await file.read()
        pil_img = Image.open(io.BytesIO(contents)).convert("RGB")
        img_np = np.array(pil_img)
        if mode == "mixed_pile":
            return _run_mixed_classification(img_np)
        return _run_classification(img_np)
    except Exception as e:
        logger.error(f"Classification error: {e}", exc_info=True)
        raise HTTPException(status_code=500, detail=f"Loi xu ly anh AI: {str(e)}")


@app.post("/api/ai/classify-base64")
async def classify_base64(req: ClassifyBase64Request, mode: Optional[str] = "single"):
    try:
        data = req.image_base64
        if "base64," in data:
            data = data.split("base64,")[1]
        raw_bytes = base64.b64decode(data)
        pil_img = Image.open(io.BytesIO(raw_bytes)).convert("RGB")
        img_np = np.array(pil_img)
        target_mode = req.mode or mode or "single"
        if target_mode == "mixed_pile":
            return _run_mixed_classification(img_np)
        return _run_classification(img_np)
    except Exception as e:
        logger.error(f"Classification base64 error: {e}", exc_info=True)
        raise HTTPException(status_code=500, detail=f"Loi xu ly anh base64: {str(e)}")


if __name__ == "__main__":
    import uvicorn
    port = int(os.environ.get("PORT", 5005))
    logger.info(f"Khoi chay ReTrack AI Service tren cong {port}...")
    uvicorn.run("server:app", host="0.0.0.0", port=port, reload=False)

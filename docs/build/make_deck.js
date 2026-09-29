// 機能説明書 (スライド) を pptxgenjs で生成する。画像は ./img に切り出し済み。
const pptxgen = require("pptxgenjs");
const path = require("path");

const IMG = (f) => path.join(__dirname, "img", f);
const OUT = path.join(__dirname, "..", "建物3D_CADシミュレーション_機能説明書.pptx");

const C = {
  dark: "26303B", accent: "E07A2F", light: "F1F3F5", text: "1F2933", muted: "5B6672", white: "FFFFFF", line: "D5DAE0",
};
const FONT = "Yu Gothic";
const pres = new pptxgen();
pres.layout = "LAYOUT_WIDE"; // 13.333 x 7.5
pres.title = "建物3D CAD・シミュレーション学習ツール 機能説明書";
pres.author = "BuildingSim";
pres.theme = { headFontFace: FONT, bodyFontFace: FONT };

let pageNo = 0;
const TOTAL = 25;

function shadow() { return { type: "outer", color: "000000", opacity: 0.18, blur: 6, offset: 2, angle: 90 }; }

function base(title, sub) {
  const s = pres.addSlide();
  pageNo++;
  s.background = { color: C.white };
  s.addText(title, { x: 0.5, y: 0.32, w: 12.3, h: 0.62, fontFace: FONT, fontSize: 26, bold: true, color: C.text, margin: 0, isTextBox: true });
  if (sub) s.addText(sub, { x: 0.5, y: 0.94, w: 12.3, h: 0.36, fontFace: FONT, fontSize: 13, color: C.muted, margin: 0, isTextBox: true });
  s.addText("建物3D CAD・シミュレーション学習ツール　機能説明書", { x: 0.5, y: 7.08, w: 7, h: 0.25, fontFace: FONT, fontSize: 9, color: "8A94A0", margin: 0, isTextBox: true });
  s.addText(`${pageNo} / ${TOTAL}`, { x: 11.83, y: 7.08, w: 1, h: 0.25, fontFace: FONT, fontSize: 9, color: "8A94A0", align: "right", margin: 0, isTextBox: true });
  return s;
}

function shot(s, file, x, y, w, h) {
  s.addShape(pres.shapes.RECTANGLE, { x: x - 0.04, y: y - 0.04, w: w + 0.08, h: h + 0.08, fill: { color: C.white }, line: { color: C.line, width: 0.75 }, shadow: shadow() });
  s.addImage({ path: IMG(file), x, y, w, h });
}

function badge(s, n, x, y, d = 0.36, size = 12) {
  s.addShape(pres.shapes.OVAL, { x, y, w: d, h: d, fill: { color: C.accent }, line: { color: C.white, width: 1 } });
  s.addText(String(n), { x, y, w: d, h: d, fontFace: FONT, fontSize: size, bold: true, color: C.white, align: "center", valign: "middle", margin: 0, isTextBox: true });
}

/** 番号バッジ + 見出し + 説明 の縦並び */
function points(s, items, x, y, w, h) {
  const gap = h / items.length;
  items.forEach(([head, body], i) => {
    const yy = y + gap * i;
    badge(s, i + 1, x, yy + 0.02);
    s.addText(head, { x: x + 0.5, y: yy, w: w - 0.5, h: 0.36, fontFace: FONT, fontSize: 14, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(body, { x: x + 0.5, y: yy + 0.4, w: w - 0.5, h: gap - 0.5, fontFace: FONT, fontSize: 11.5, color: C.muted, valign: "top", margin: 0, lineSpacingMultiple: 1.15, isTextBox: true });
  });
}

function note(s, text, x, y, w) {
  s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y, w, h: 0.5, fill: { color: C.light }, line: { color: C.light }, rectRadius: 0.08 });
  s.addText(text, { x: x + 0.15, y, w: w - 0.3, h: 0.5, fontFace: FONT, fontSize: 10.5, color: C.text, valign: "middle", margin: 0, isTextBox: true });
}

// タブ画面の切り出しは 1081 x 805 (比 1.343)
const TAB_H = 5.55, TAB_W = TAB_H * 1081 / 805;
function feature(title, sub, img, items, noteText) {
  const s = base(title, sub);
  shot(s, img, 0.5, 1.45, TAB_W, TAB_H);
  const x = 0.5 + TAB_W + 0.45, w = 13.333 - 0.5 - x;
  points(s, items, x, 1.5, w, noteText ? 4.75 : 5.5);
  if (noteText) note(s, noteText, x, 6.45, w);
  return s;
}

// ---------------------------------------------------------------- 1 表紙
{
  const s = pres.addSlide(); pageNo++;
  s.background = { color: C.dark };
  s.addText("機能説明書", { x: 0.6, y: 1.25, w: 5.8, h: 0.4, fontFace: FONT, fontSize: 16, bold: true, color: C.accent, margin: 0, isTextBox: true });
  s.addText("建物 3D CAD・\nシミュレーション\n学習ツール", { x: 0.6, y: 1.75, w: 6.2, h: 2.5, fontFace: FONT, fontSize: 38, bold: true, color: C.white, margin: 0, lineSpacingMultiple: 1.05, isTextBox: true });
  s.addText("パラメーターを選ぶだけで、3D モデル・図面・日影/日射/熱負荷/地震のシミュレーション・積算・見積・工程管理まで", { x: 0.6, y: 4.45, w: 5.9, h: 0.9, fontFace: FONT, fontSize: 14, color: "C9D1DA", margin: 0, isTextBox: true });
  s.addText("C# / .NET 10 WinForms　・　学習用　・　2026年9月", { x: 0.6, y: 6.55, w: 6, h: 0.3, fontFace: FONT, fontSize: 11, color: "8A96A3", margin: 0, isTextBox: true });
  s.addImage({ path: IMG("office_render.png"), x: 6.95, y: 1.2, w: 5.9, h: 5.9 / 1.6, shadow: shadow() });
  s.addText("S造12階オフィスビル (東京都千代田区丸の内) の 3D モデル", { x: 6.95, y: 4.98, w: 5.9, h: 0.3, fontFace: FONT, fontSize: 10, color: "8A96A3", margin: 0, isTextBox: true });
}

// ---------------------------------------------------------------- 2 概要
{
  const s = base("このツールでできること", "建築の計画・環境・構造・コストの考え方を、1つの画面で試しながら学ぶためのデスクトップアプリ");
  const stats = [["12", "機能タブ", "3D・図面・日影・日射・熱負荷・地震・積算・見積・地域調査・工程・公開情報・解説"],
                 ["2.5秒", "年間日射の計算", "Intel N95 (4コア) で計測。GPU なしで動く"],
                 ["121件", "自動テスト", "形状・太陽位置・日影・熱・地震・積算・工程・地域情報の解釈を検証"]];
  stats.forEach(([big, label, desc], i) => {
    const x = 0.5 + i * 4.18;
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y: 1.6, w: 3.96, h: 2.3, fill: { color: C.light }, line: { color: C.light }, rectRadius: 0.1 });
    s.addText(big, { x: x + 0.3, y: 1.75, w: 3.4, h: 0.95, fontFace: FONT, fontSize: 44, bold: true, color: C.accent, margin: 0, isTextBox: true });
    s.addText(label, { x: x + 0.3, y: 2.7, w: 3.4, h: 0.4, fontFace: FONT, fontSize: 15, bold: true, color: C.text, margin: 0, isTextBox: true });
    s.addText(desc, { x: x + 0.3, y: 3.1, w: 3.4, h: 0.7, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
  });
  const cols = [["学習用の概略値", "U値・単価・歩掛りなどは公開資料の代表値を丸めた目安。式と根拠を画面に表示し、値を変えて結果の変化を確かめられる。"],
                ["低スペック PC で動く", "3D は C# だけで書いたソフトウェアレンダラー (Zバッファ + シャドウマップ)。ドラッグ中は半分の解像度で描いて軽くする。"],
                ["公開情報を自動取得", "国土地理院 (住所・標高)、Open-Meteo (過去気象)、OpenStreetMap (周辺建物) を API キーなしで取得し、キャッシュする。"]];
  cols.forEach(([h, b], i) => {
    const x = 0.5 + i * 4.18;
    badge(s, i + 1, x, 4.35);
    s.addText(h, { x: x + 0.5, y: 4.33, w: 3.4, h: 0.4, fontFace: FONT, fontSize: 15, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(b, { x: x + 0.5, y: 4.78, w: 3.45, h: 1.6, fontFace: FONT, fontSize: 12, color: C.muted, margin: 0, lineSpacingMultiple: 1.2, isTextBox: true });
  });
}

// ---------------------------------------------------------------- 3 画面構成
{
  const s = base("画面の構成", "左でパラメーターを選び、右のタブで結果を見る。値を変えると 0.25 秒後に自動で作り直される");
  const W = 8.4; // full.png は 1424 x 861
  const fx = 0.5, fy = 1.45, fh = W * 861 / 1424;
  shot(s, "full.png", fx, fy, W, fh);
  const P = (px, py) => [fx + px / 1424 * W - 0.2, fy + py / 861 * fh - 0.2];
  const marks = [[60, 42], [175, 330], [640, 68], [800, 100], [960, 520]];
  marks.forEach(([px, py], i) => { const [x, y] = P(px, py); badge(s, i + 1, x, y, 0.42, 14); });
  points(s, [
    ["メニュー", "プロジェクトの保存・読込、OBJ / STL / DXF の書き出し、表示中の画面の PNG 保存"],
    ["パラメーター", "プリセット・建物の形・外皮の性能・敷地と地点・日時 (太陽の位置)・モデルの概要"],
    ["機能タブ", "3D モデル〜解説まで 12 タブ。積算・見積・工程は常に最新のモデルで自動計算"],
    ["操作バー", "表示モード・視点・計算ボタン・保存ボタンなど、タブごとの操作"],
    ["表示領域", "3D ビュー・図面・グラフ・表。3D はマウスで回転・移動・拡大縮小"],
  ], 9.45, 1.5, 3.4, 5.5);
}

// ---------------------------------------------------------------- 4 機能一覧
{
  const s = base("機能一覧", "12 のタブと書き出し機能");
  const cards = [
    ["3D モデル", "陰影+線・ワイヤー・X線、太陽と影、1日の影のアニメーション"],
    ["図面", "配置図・1階平面図、4面の立面図 (陰線処理)、DXF 書き出し"],
    ["日影図", "冬至日の時刻日影線・等時間日影線、5m/10m ラインの規制判定"],
    ["日射シミュレーション", "外壁・屋根の区画ごとの日射量ヒートマップ、方位別集計"],
    ["熱負荷", "UA 値、月別の暖房・冷房負荷 (月別計算法)"],
    ["地震 (構造)", "Ai 分布の層せん断力、層間変形角、誇張した変形図"],
    ["積算", "3D モデルから 15 工種の工事数量を概算、算出根拠つき"],
    ["見積", "数量×単価 + 諸経費 + 消費税、単価の上書き、A4 見積書"],
    ["地域調査 (見積別紙)", "住所から人口動態・交通・施設・ハザード等を集め、見積書の別紙に"],
    ["工程管理", "CPM・ガントチャート、実績進捗と遅れ判定、S カーブ、施工ステップ 3D"],
    ["公開情報の取得", "住所検索・標高・過去気象・周辺建物を API で取得"],
    ["解説・書き出し", "計算方法の解説、PNG / CSV / OBJ / STL / DXF / プロジェクト保存"],
  ];
  cards.forEach(([h, b], i) => {
    const x = 0.5 + (i % 4) * 3.13, y = 1.5 + Math.floor(i / 4) * 1.82;
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y, w: 2.95, h: 1.62, fill: { color: C.light }, line: { color: C.light }, rectRadius: 0.08 });
    badge(s, i + 1, x + 0.2, y + 0.2, 0.36, 11);
    s.addText(h, { x: x + 0.66, y: y + 0.18, w: 2.2, h: 0.4, fontFace: FONT, fontSize: 14, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(b, { x: x + 0.2, y: y + 0.7, w: 2.6, h: 0.82, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, lineSpacingMultiple: 1.1, isTextBox: true });
  });
}

// ---------------------------------------------------------------- 5 操作の流れ
{
  const s = base("基本的な操作の流れ", "プリセットから始めて、値を変えながら結果を比べる");
  const steps = [
    ["プリセットを選ぶ", "戸建住宅・マンション・オフィス・学校・商業施設・タワーの 6 種から［適用］"],
    ["地点を決める", "公開情報タブで住所を検索し、標高・気象・周辺建物をまとめて取得"],
    ["形を調整する", "寸法・階数・屋根・窓面積率・庇・方位などを変えると 3D がすぐ更新"],
    ["計算する", "日影・日射・熱負荷・地震は［計算］ボタンで実行 (数秒以内)"],
    ["コストと工程", "積算・見積・工程は自動更新。単価や実績進捗を入力して確かめる"],
    ["保存する", "画像・CSV・3D/図面、見積書＋別紙の PDF、プロジェクト (*.bsim.json)"],
  ];
  steps.forEach(([h, b], i) => {
    const x = 0.5 + i * 2.08, y = 1.7;
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y, w: 1.92, h: 3.6, fill: { color: i % 2 ? C.light : "E6EAEE" }, line: { color: C.light }, rectRadius: 0.08 });
    s.addText(String(i + 1).padStart(2, "0"), { x: x + 0.2, y: y + 0.2, w: 1.5, h: 0.8, fontFace: FONT, fontSize: 36, bold: true, color: C.accent, margin: 0, isTextBox: true });
    s.addText(h, { x: x + 0.2, y: y + 1.1, w: 1.6, h: 0.7, fontFace: FONT, fontSize: 14, bold: true, color: C.text, margin: 0, valign: "top", isTextBox: true });
    s.addText(b, { x: x + 0.2, y: y + 1.85, w: 1.58, h: 1.6, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, valign: "top", lineSpacingMultiple: 1.15, isTextBox: true });
  });
  note(s, "ヒント: 断熱等級・窓ガラス・窓面積率・正面の方位を 1 つずつ変えて、日射・熱負荷・見積がどう変わるかを比べると、設計の考え方がつかみやすくなります。", 0.5, 5.75, 12.33);
}

// ---------------------------------------------------------------- 6 パラメーター
{
  const s = base("パラメーターの選択", "左パネルの 5 つのグループ。数値は範囲外なら自動で丸め、丸めた内容をステータスバーに表示");
  const ph = 5.55, pw = ph * 338 / 805;
  shot(s, "params.png", 0.5, 1.45, pw, ph);
  points(s, [
    ["建物の形", "用途 (戸建住宅/集合住宅/事務所/店舗/学校)、構造 (木造/S造/RC造)、平面形状 5 種、間口・奥行・翼の太さ、階数・階高、屋根 4 種と勾配、窓面積率、庇の出、柱スパン、正面の方位"],
    ["外皮の性能", "断熱 (無断熱〜HEAT20 G2 の 5 段階)、窓ガラス (単板〜Low-E トリプルの 5 種)。熱負荷と見積の単価に反映"],
    ["敷地・地点", "主要 8 都市または緯度経度、敷地の幅、地震地域係数 Z、地盤種別"],
    ["日時", "3D の太陽と影の日付・時刻。冬至・夏至ボタン、1 日の再生"],
  ], 0.5 + pw + 0.45, 1.5, 5.4, 5.5);
  const x = 9.35;
  s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y: 1.5, w: 3.48, h: 5.45, fill: { color: C.light }, line: { color: C.light }, rectRadius: 0.08 });
  s.addText("プリセット 6 種", { x: x + 0.25, y: 1.65, w: 3, h: 0.4, fontFace: FONT, fontSize: 14, bold: true, color: C.text, margin: 0, isTextBox: true });
  const presets = ["戸建住宅 (木造2階・切妻)", "中層マンション (RC 8階)", "オフィスビル (S造 12階)", "学校 (RC 4階・L字)", "中庭型商業施設 (S造 3階・ロの字)", "円形タワー (RC 20階)"];
  s.addText(presets.map((t, i) => ({ text: t, options: { bullet: true, breakLine: i < presets.length - 1 } })),
    { x: x + 0.25, y: 2.15, w: 3.05, h: 3.3, fontFace: FONT, fontSize: 12, color: C.text, margin: 0, paraSpaceAfter: 8, valign: "top", isTextBox: true });
  s.addText("［適用］で寸法・構造・外皮をまとめて設定。地点はそのまま残る。", { x: x + 0.25, y: 5.7, w: 3.05, h: 1.0, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
}

// ---------------------------------------------------------------- 7〜
feature("3D モデル", "パラメーターから作った建物を CAD 風に表示。地点と日時から太陽の位置を計算して影を落とす", "t3d.png", [
  ["4 つの表示モード", "陰影 + 線 (CAD 風)・陰影のみ・ワイヤーフレーム・X 線 (透過)。透視投影と平行投影を切り替え"],
  ["太陽と影", "左の日付・時刻から太陽高度と方位を計算。「1 日を再生」で日の出から日の入りまで影が動く"],
  ["視点の操作", "左ドラッグ = 回転、右ドラッグ = 移動、ホイール = 拡大縮小。南東・北西・真上・鳥瞰・人の目線はワンクリック"],
  ["周辺建物と保存", "OpenStreetMap の周辺建物を表示。2 倍描画の高画質 PNG、OBJ / STL で書き出し"],
], "GPU を使わないソフトウェアレンダラー: 1 枚 0.1〜0.4 秒 (Intel N95)");

{
  const s = base("形と屋根のバリエーション", "平面形状 5 種 × 屋根 4 種 × 寸法・階数・窓・庇の組み合わせ");
  const gh = 5.55, gw = gh * 1920 / 1680;
  shot(s, "gallery.png", 0.5, 1.45, gw, gh);
  points(s, [
    ["平面形状", "矩形・L 字・コの字・ロの字 (中庭)・楕円。L/コ/ロは「翼の太さ」で形が変わる"],
    ["屋根", "陸屋根・切妻・寄棟・片流れ (勾配は寸で指定)。勾配屋根は矩形のときに作れる"],
    ["外壁と窓", "柱スパンで外壁を区切り、窓面積率どおりの大きさの窓を開ける。庇・バルコニーは各階に回る"],
    ["表示モード", "右下はワイヤーフレーム (学校 L 字) と X 線表示 (商業施設 ロの字)"],
  ], 0.5 + gw + 0.45, 1.5, 13.333 - 0.5 - (0.5 + gw + 0.45), 5.5);
}

feature("図面：配置図・1 階平面図", "敷地と建物・柱・窓・寸法を 2D 図面で表示", "tplan.png", [
  ["敷地と建物", "敷地境界 (一点鎖線)、建物の外形、庇の出 (破線)、正面の向きを示す矢印"],
  ["柱と窓", "柱スパンごとの柱 (構造で大きさが変わる)、1 階の窓の位置 (水色)"],
  ["寸法・方位・縮尺", "東西・南北の寸法線、方位記号、縮尺バー、画面上の縮尺 (約 1/○○)"],
  ["周辺建物", "取得した周辺建物の外形と高さ。計画地に重なる建物 (建替え前の既存建物) は除外"],
]);

feature("図面：立面図と DXF 書き出し", "4 面の立面図を陰線処理して表示し、DXF で 2D CAD に渡せる", "telev.png", [
  ["陰線処理", "3D の深度バッファで裏側に隠れる線を消し、見える線だけを図面にする"],
  ["床レベルと高さ", "各階の FL (1FL ±0、2FL +○○○○ …、RFL) と最高高さの寸法"],
  ["4 面を切替", "正面・右側面・背面・左側面。この面がどの方位を向いているかも表示"],
  ["DXF 書き出し", "配置図 + 4 面の立面図を 1 ファイルに (R12・mm・Shift_JIS)。Jw_cad や AutoCAD 系で開ける"],
]);

feature("日影図", "日影規制と同じ条件で、時刻日影線・等時間日影線を描いて判定する", "tshadow.png", [
  ["測定の条件", "冬至日 (夏至・春分・任意日も可)、真太陽時 8〜16 時、測定面 GL+1.5 / 4.0 / 6.5 m、5〜30 分刻み"],
  ["時刻日影線・等時間日影線", "各時刻の影を測定面に投影して格子に積算し、マーチングスクエア法で線を描く"],
  ["規制の判定", "敷地境界から 5〜10m と 10m 超の範囲の最大日影時間を、3h/2h・4h/2.5h・5h/3h と比較"],
  ["複合日影", "「周辺建物の影も含める」で、周りの建物と合わせた影も試せる"],
], "480×480 格子の計算が 0.1〜0.4 秒。道路・水面の緩和などは考慮しない学習用の判定");

feature("日射シミュレーション", "外壁・屋根の区画ごとに受ける日射量を計算し、色で表示する", "tsolar.png", [
  ["期間", "年間 (各月 15 日で代表)・夏至・冬至・春分・任意の 1 日"],
  ["空のモデル", "晴天モデルを気象データの月平均日射量で補正し、Erbs の式で直達日射と散乱日射に分ける"],
  ["影の判定", "太陽の位置ごとに影の深度画像 (シャドウマップ) を作り、区画ごとに 5 点で判定。周辺建物の影も考慮"],
  ["集計と保存", "方位別の面積・平均・合計を表に表示。区画ごとの値を CSV で保存"],
], "年間計算は太陽位置 約 150 通り・4 スレッド並列で 2.5 秒 (周辺建物込み 4.5 秒)");

feature("熱負荷", "外皮の性能と気象データから、月別の暖房・冷房負荷を簡易計算する", "tthermal.png", [
  ["熱が逃げる量", "外壁・窓・屋根・床の U 値 × 面積 (ΣUA) と換気。UA 値 (外皮平均熱貫流率) を表示"],
  ["熱が入る量", "窓からの日射 (年間の日射計算を利用) と、用途ごとの内部発熱 (人・照明・機器)"],
  ["月別計算法", "建物の熱容量から「取得熱の利用効率」を求める ISO 13790 の考え方を簡略化"],
  ["比べて学ぶ", "断熱等級・窓ガラス・窓面積率・方位・設定温度・換気回数を変えて結果を比べる"],
]);

feature("地震 (構造)", "建築基準法の地震層せん断力 (Ai 分布) の式を順にたどる", "tseis.png", [
  ["地震力の計算", "固有周期 T → 振動特性係数 Rt → Ai 分布 → 層せん断力係数 Ci → 層せん断力 Qi"],
  ["層間変形角", "構造種別ごとの重さ・剛さの目安から層間変位を求め、1/200 以内かを判定"],
  ["変形図", "変位を数十〜数百倍に誇張した 3D。層間変形角が大きい階ほど赤く表示"],
  ["条件の切替", "C0 = 0.2 (中地震) / 1.0 (大地震)、揺らす方向、剛性の倍率、誇張の倍率"],
]);

feature("積算", "3D モデルの寸法から工種別の工事数量を自動で拾う", "tqty.png", [
  ["15 工種を自動で拾う", "仮設・土工・杭・基礎・躯体・屋根防水・外装・建具・断熱・内装・電気・給排水・空調・昇降機・外構"],
  ["構造で変わる躯体", "RC 造: コンクリート・鉄筋・型枠 / S 造: 鉄骨・デッキ・耐火被覆 / 木造: 構造材・合板・金物"],
  ["条件で決まる項目", "杭は 4 階以上か軟弱地盤。EV は 4 階以上などで延床 3,000m² ごとに 1 台"],
  ["算出根拠つき", "「延床面積 × 0.85 m³/m²」のような式を行ごとに表示。CSV で保存"],
], "モデルを変えるとすぐ再計算。係数は公開資料の目安を丸めた学習用の値");

feature("見積", "数量 × 単価に諸経費と消費税を積み上げて見積金額を出す", "test.png", [
  ["直接工事費", "積算の数量 × 単価 (材料 + 労務)。単価は構造・断熱等級・ガラス・用途で変わる"],
  ["単価の上書き", "単価のセルを直接編集 (上書きはオレンジ色)。［単価を既定に戻す］で元に戻る"],
  ["諸経費の率", "地域・時期係数、共通仮設費・現場管理費・一般管理費等の率 (%) を変更"],
  ["見積書と内訳", "右側に A4 の見積書をプレビュー。画像で保存、内訳は CSV で保存"],
]);

{
  const s = base("見積書", "工種別の内訳と諸経費を積み上げ、床面積あたりの金額を統計の目安と比べる");
  const flow = [["直接工事費", "数量 × 単価 の合計"], ["＋ 共通仮設費", "直接工事費 × 5%"], ["＋ 現場管理費", "(直接 + 共通仮設) × 8%"],
                ["＋ 一般管理費等", "工事原価 × 7%"], ["＋ 消費税", "工事価格 × 10%"]];
  flow.forEach(([h, b], i) => {
    const y = 1.55 + i * 0.84;
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x: 0.5, y, w: 4.3, h: 0.7, fill: { color: i === 0 ? "E6EAEE" : C.light }, line: { color: C.light }, rectRadius: 0.06 });
    s.addText(h, { x: 0.7, y, w: 2.1, h: 0.7, fontFace: FONT, fontSize: 14, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(b, { x: 2.75, y, w: 2.0, h: 0.7, fontFace: FONT, fontSize: 11, color: C.muted, valign: "middle", margin: 0, isTextBox: true });
  });
  s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x: 0.5, y: 5.8, w: 4.3, h: 0.9, fill: { color: C.dark }, line: { color: C.dark }, rectRadius: 0.06 });
  s.addText([{ text: "＝ 御見積金額 (税込)", options: { fontSize: 15, bold: true, color: C.white } }],
    { x: 0.7, y: 5.8, w: 3.9, h: 0.9, fontFace: FONT, valign: "middle", margin: 0, isTextBox: true });
  // 例の数値
  s.addText("31.7", { x: 5.3, y: 1.6, w: 2.7, h: 1.0, fontFace: FONT, fontSize: 54, bold: true, color: C.accent, margin: 0, isTextBox: true });
  s.addText("万円/m²", { x: 5.3, y: 2.6, w: 2.7, h: 0.4, fontFace: FONT, fontSize: 15, bold: true, color: C.text, margin: 0, isTextBox: true });
  s.addText("中層マンション (RC 8 階・延床 4,032m²) の例。統計の目安 約 35 万円/m² と並べて表示", { x: 5.3, y: 3.05, w: 2.8, h: 1.1, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
  s.addText("14.1", { x: 5.3, y: 4.35, w: 2.7, h: 1.0, fontFace: FONT, fontSize: 54, bold: true, color: C.accent, margin: 0, isTextBox: true });
  s.addText("億円 (税込)", { x: 5.3, y: 5.35, w: 2.7, h: 0.4, fontFace: FONT, fontSize: 15, bold: true, color: C.text, margin: 0, isTextBox: true });
  s.addText("同じ建物の御見積金額。工期は工程管理の結果 (約 11 か月) を載せる", { x: 5.3, y: 5.8, w: 2.8, h: 0.9, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
  const qh = 5.55, qw = qh * 1240 / 1754;
  shot(s, "quote.png", 13.333 - 0.5 - qw, 1.45, qw, qh);
}

// ---------------------------------------------------------------- 地域調査 (見積別紙)
feature("地域調査 (見積別紙)", "住所から地域の公開情報を集め、見積書の別紙「立地・地域情報調査書」を作る", "tregion.png", [
  ["住所から自動で収集", "公開情報タブで住所を検索し［地域情報を収集］。国土地理院の逆ジオコーダで市区町村コードを求め、各統計に結び付ける"],
  ["人口動態は行政の発表値", "総務省 住民基本台帳 (令和8年1月1日現在の人口・世帯、令和7年の出生・死亡・転入・転出) と国勢調査の推移 (1980〜2015年)"],
  ["交通・施設・地域の特色", "最寄り駅と徒歩分数 (80m = 1分)、学校・病院・スーパーなど 15 種類の施設、Wikipedia の概要と全国比較の特徴"],
  ["見積書と一緒に PDF", "「見積書＋別紙を PDF 保存」で 7 ページの PDF に。見積書の備考に「添付: 別紙…」が入る"],
], "1 地点 約 1 分 (2 回目からはキャッシュ)。取得に失敗した情報源は別紙に明記して続行");

{
  const s = base("別紙の構成 (A4 6 ページ)", "集めた情報を、見積書に添える資料としてページごとにまとめる (例: 東京都江東区亀戸六丁目)");
  const caps = [["所在地と要点", "位置図・標高・自動で書いた要点"], ["人口と人口動態", "推移・動態・年齢構成"], ["交通と公共施設", "駅・バス停・15 種類の施設"],
                ["地域の特色", "概要・全国比較・名所"], ["不利益事項の確認", "ハザード判定・周辺環境"], ["確認事項と出典", "要確認 10 項目・出典一覧"]];
  const w = 1.95, h = w * 1754 / 1240;
  caps.forEach(([t, b], i) => {
    const x = 0.5 + i * (w + 0.126);
    shot(s, `region${i + 1}.png`, x, 1.45, w, h);
    badge(s, i + 1, x, 1.45 + h + 0.18, 0.34, 11);
    s.addText(t, { x: x + 0.42, y: 1.45 + h + 0.15, w: w - 0.4, h: 0.4, fontFace: FONT, fontSize: 12.5, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(b, { x, y: 1.45 + h + 0.6, w, h: 0.5, fontFace: FONT, fontSize: 10.5, color: C.muted, margin: 0, isTextBox: true });
  });
  const y0 = 5.55;
  s.addText("情報源 (すべて API キー不要)", { x: 0.5, y: y0, w: 5, h: 0.35, fontFace: FONT, fontSize: 13, bold: true, color: C.text, margin: 0, isTextBox: true });
  const srcs = ["国土地理院 (逆ジオコーダ・標高・地図)", "総務省 住民基本台帳", "e-Stat 統計LOD (国勢調査)", "ハザードマップポータルサイト",
                "OpenStreetMap", "HeartRails Express (駅)", "Wikipedia / Wikidata"];
  let x = 0.5, y = y0 + 0.45;
  srcs.forEach((t) => {
    const cw = 0.3 + t.length * 0.135;
    if (x + cw > 12.83) { x = 0.5; y += 0.5; }
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y, w: cw, h: 0.38, fill: { color: C.light }, line: { color: C.line, width: 0.5 }, rectRadius: 0.08 });
    s.addText(t, { x, y, w: cw, h: 0.38, fontFace: FONT, fontSize: 10.5, color: C.text, align: "center", valign: "middle", margin: 0, isTextBox: true });
    x += cw + 0.15;
  });
}

{
  const s = base("不利益事項の確認 (5・6 ページ)", "宅地建物取引の重要事項説明で問題になりやすい事項を、公開データで確認できる範囲まで自動でまとめる");
  const h = 5.55, w = h * 1240 / 1754;
  shot(s, "region5.png", 0.5, 1.45, w, h);
  shot(s, "region6.png", 0.5 + w + 0.25, 1.45, w, h);
  const x = 0.5 + 2 * w + 0.7, tw = 13.333 - 0.5 - x;
  points(s, [
    ["ハザードの判定", "重ねるハザードマップのタイルの色を計画地と周囲約 50m で読み、浸水深 (8 区分) と土砂災害のイエロー/レッドゾーンを判定"],
    ["対象の区域", "洪水 (想定最大規模)・高潮・津波の浸水想定区域、土砂災害警戒区域 (土石流・急傾斜地・地すべり)"],
    ["周辺環境", "墓地・鉄道・幹線道路・変電所・高圧線・工場など 14 種類を、距離の基準つきで抽出 (OpenStreetMap)"],
    ["自動で確認できない事項", "用途地域・心理的瑕疵・土壌汚染・埋蔵文化財など 10 項目は「要確認」とし、確認先と並べる"],
  ], x, 1.5, tw, 4.6);
  note(s, "例: 江東区亀戸六丁目は洪水 1.0〜3.0m・高潮 3.0〜5.0m の区域内", x, 6.3, tw);
}

feature("工程管理", "数量と歩掛りから工期を出し、クリティカルパス法で工程表を作る", "tsched.png", [
  ["工程の作成", "数量 ÷ 1 日あたりの施工量で日数を決め、完了→開始・開始→開始・完了→完了 (+ずらし日数) でつなぐ"],
  ["クリティカルパス", "各作業の最早開始・最遅完了と余裕日数を計算し、余裕 0 の作業を赤で表示"],
  ["稼働日カレンダー", "週休 2 日 / 週休 1 日、年末年始・お盆は休み。作業員の多さで工期が変わる"],
  ["進捗と出来高", "実績 % を入れると基準日の遅れと竣工の遅れ見込みを表示。出来高 S カーブと SPI"],
], "工期の例: 戸建 3.4 か月 / RC 8 階 11 か月 / S 造 12 階 15 か月 / RC 20 階 22 か月");

{
  const s = base("施工ステップ 3D", "表示日のスライダーを動かすと、工程表どおりに建設途中の姿を 3D で表示する");
  const caps = [["工期の 20%", "根切り (掘削範囲を土色で表示)"], ["工期の 40%", "躯体が 2 階まで立ち上がり、足場が追従"],
                ["工期の 60%", "躯体が上層へ。外装前の窓は開口のまま"], ["工期の 80%", "躯体完了・外装仕上げ。足場の解体へ"]];
  caps.forEach(([h, b], i) => {
    const w = 2.95, hh = w * 370 / 630, x = 0.5 + i * 3.13;
    shot(s, `stage${i + 1}.png`, x, 1.5, w, hh);
    badge(s, i + 1, x, 1.5 + hh + 0.2);
    s.addText(h, { x: x + 0.48, y: 1.5 + hh + 0.18, w: 2.4, h: 0.4, fontFace: FONT, fontSize: 14, bold: true, color: C.text, valign: "middle", margin: 0, isTextBox: true });
    s.addText(b, { x: x + 0.48, y: 1.5 + hh + 0.6, w: 2.45, h: 0.7, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
  });
  const gy = 4.75, gh = 2.2, gw = gh * 1800 / 700; // 上の説明文 (〜4.55) と重ならない位置
  shot(s, "gantt.png", 0.5, gy, gw, gh);
  s.addText("工程表と連動する", { x: 0.5 + gw + 0.4, y: gy, w: 13.333 - 0.5 - (0.5 + gw + 0.4), h: 0.4, fontFace: FONT, fontSize: 14, bold: true, color: C.text, margin: 0, isTextBox: true });
  s.addText("スライダーの日付は工程表と S カーブの緑の線 (表示日) に反映。「実績で表示」にすると、入力した実績進捗で建物の姿を描くので、予定と実績の差を 3D で見比べられる。", { x: 0.5 + gw + 0.4, y: gy + 0.5, w: 13.333 - 0.5 - (0.5 + gw + 0.4), h: 1.2, fontFace: FONT, fontSize: 12, color: C.muted, margin: 0, lineSpacingMultiple: 1.2, isTextBox: true });
}

feature("公開情報の取得", "API キー不要の公開データで、地点・気象・周辺建物を取り込む", "tpublic.png", [
  ["国土地理院", "住所 → 緯度経度 (住所検索)、緯度経度 → 市区町村コード (逆ジオコーダ)・標高、地図タイル"],
  ["Open-Meteo 過去気象", "指定した年の日別の気温・日射量・風速・降水量を月別に集計 (ERA5 再解析、CC BY 4.0)"],
  ["OpenStreetMap", "Overpass API で半径 30〜500m の建物の外形と高さ (height / 階数タグ、無ければ 7m)"],
  ["キャッシュと内蔵値", "取得結果は %LOCALAPPDATA%\\BuildingSim\\cache に保存。オフライン時は主要 8 都市の概略値"],
], "取得ログに URL とキャッシュ利用状況を表示。出典・ライセンスのリンクを画面下に表示");

{
  const s = base("解説タブと書き出し形式", "計算の考え方は解説タブで確認でき、結果はさまざまな形式で持ち出せる");
  const gw = 5.4, gh = gw * 805 / 1081;
  shot(s, "tguide.png", 0.5, 1.45, gw, gh);
  s.addText("解説タブ: 画面の使い方、各シミュレーションの計算方法と式、数値の出典の考え方を掲載", { x: 0.5, y: 1.45 + gh + 0.2, w: gw, h: 0.7, fontFace: FONT, fontSize: 11, color: C.muted, margin: 0, isTextBox: true });
  const hdr = (t) => ({ text: t, options: { bold: true, color: C.white, fill: { color: C.dark } } });
  const rows = [
    [hdr("形式"), hdr("内容"), hdr("開けるソフト")],
    ["PNG", "各画面・3D の高画質画像・見積書・工程表", "画像ビューアー・Office"],
    ["PDF", "見積書 + 別紙「立地・地域情報調査書」(7 ページ)", "PDF ビューアー"],
    ["OBJ + MTL", "3D モデル (Y 軸が上、m)", "Blender・3D ビューアー"],
    ["STL", "3D モデル (バイナリ、mm)", "3D プリンタのスライサー"],
    ["DXF (R12)", "配置図 + 4 面の立面図 (mm)", "Jw_cad・AutoCAD 系"],
    ["CSV", "日影・日射・熱負荷・地震・積算・見積・工程", "Excel (BOM 付き UTF-8)"],
    ["*.bsim.json", "建物・単価の上書き・諸経費率・工程条件・実績", "このツール (プロジェクト)"],
  ];
  s.addTable(rows, {
    x: 6.35, y: 1.5, w: 6.48, colW: [1.35, 3.08, 2.05], fontFace: FONT, fontSize: 11.5, color: C.text,
    border: { type: "solid", pt: 0.75, color: C.line }, rowH: 0.62, valign: "middle", margin: 0.08,
  });
}

// ---------------------------------------------------------------- 22 動作環境・注意事項
{
  const s = pres.addSlide(); pageNo++;
  s.background = { color: C.dark };
  s.addText("動作環境と注意事項", { x: 0.5, y: 0.45, w: 12.3, h: 0.7, fontFace: FONT, fontSize: 30, bold: true, color: C.white, margin: 0, isTextBox: true });
  const cols = [
    ["動作環境", ["Windows 11 (64bit) で動作確認", ".NET 10 デスクトップ ランタイム", "GPU 不要 (CPU だけで描画・計算)", "実測 Intel N95 4 コア: 3D 描画 0.1〜0.4 秒、日影図 0.1〜0.4 秒、年間日射 2.5 秒"]],
    ["起動と保存先", ["デスクトップのショートカット「建物3D CAD シミュレーション」", "本体: publish フォルダの BuildingSim.App.exe", "画像・CSV の既定の保存先: ドキュメント\\BuildingSim", "--capture で全画面を自動撮影 (確認用)"]],
    ["注意事項", ["U 値・単価・歩掛り・重量・剛性は公開資料の代表値を丸めた学習用の目安", "設計・確認申請・見積・契約・施工計画には使えない", "日影判定は道路・水面の緩和や用途地域の指定を考慮しない", "公開データは各提供元の利用条件と出典表示に従う"]],
  ];
  cols.forEach(([h, items], i) => {
    const x = 0.5 + i * 4.18;
    s.addShape(pres.shapes.ROUNDED_RECTANGLE, { x, y: 1.55, w: 3.96, h: 4.6, fill: { color: "313D4A" }, line: { color: "313D4A" }, rectRadius: 0.1 });
    badge(s, i + 1, x + 0.3, 1.8);
    s.addText(h, { x: x + 0.8, y: 1.78, w: 3.0, h: 0.4, fontFace: FONT, fontSize: 16, bold: true, color: C.white, valign: "middle", margin: 0, isTextBox: true });
    s.addText(items.map((t, k) => ({ text: t, options: { bullet: true, breakLine: k < items.length - 1 } })),
      { x: x + 0.3, y: 2.45, w: 3.4, h: 3.5, fontFace: FONT, fontSize: 13, color: "D9E0E7", margin: 0, paraSpaceAfter: 12, valign: "top", isTextBox: true });
  });
}

pres.writeFile({ fileName: OUT }).then((f) => console.log("written", f, "slides", pageNo));

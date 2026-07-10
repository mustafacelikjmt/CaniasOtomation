const form = document.querySelector('#automation-form');
const startButton = document.querySelector('#start-button');
const cancelButton = document.querySelector('#cancel-button');
const formError = document.querySelector('#form-error');
const passwordInput = document.querySelector('#password');
const passwordHint = document.querySelector('#password-hint');
const statusDot = document.querySelector('#status-dot');
const statusLabel = document.querySelector('#status-label');
const statusTitle = document.querySelector('#status-title');
const statusMessage = document.querySelector('#status-message');
const progressBar = document.querySelector('#progress-bar');
const progressText = document.querySelector('#progress-text');

let currentJobId = null;
let pollTimer = null;

async function loadProfile() {
  try {
    const response = await fetch('/api/profile', { credentials: 'same-origin' });
    if (!response.ok) return;
    const profile = await response.json();
    form.baseUrl.value = profile.baseUrl;
    form.username.value = profile.username;
    if (profile.hasSavedCredentials) {
      passwordInput.required = false;
      passwordInput.placeholder = 'Kayıtlı parola kullanılacak';
      passwordHint.textContent = 'Parolanız şifreli olarak hatırlandı; değiştirmek için yeni parola yazın.';
    } else {
      passwordInput.required = true;
    }
  } catch {
    showError('Uygulama ayarları yüklenemedi. Sayfayı yenileyin.');
  }
}

form.addEventListener('submit', async (event) => {
  event.preventDefault();
  hideError();
  setBusy(true);

  const data = new FormData(form);
  const payload = {
    baseUrl: data.get('baseUrl'),
    username: data.get('username'),
    password: data.get('password') || null,
    rememberMe: data.get('rememberMe') === 'on',
    workLocation: data.get('workLocation'),
    copyCount: Number(data.get('copyCount')),
    rowNumber: Number(data.get('rowNumber'))
  };

  try {
    const response = await fetch('/api/automation/jobs', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      credentials: 'same-origin',
      body: JSON.stringify(payload)
    });
    const body = await response.json();
    if (!response.ok) {
      const validation = body.errors ? Object.values(body.errors).flat().join(' ') : body.detail;
      throw new Error(validation || 'Otomasyon başlatılamadı.');
    }

    currentJobId = body.id;
    renderJob(body);
    cancelButton.hidden = false;
    schedulePoll();
  } catch (error) {
    showError(error.message);
    setBusy(false);
  } finally {
    payload.password = null;
    passwordInput.value = '';
  }
});

cancelButton.addEventListener('click', async () => {
  if (!currentJobId) return;
  cancelButton.disabled = true;
  await fetch(`/api/automation/jobs/${currentJobId}`, {
    method: 'DELETE',
    credentials: 'same-origin'
  });
});

function schedulePoll() {
  clearTimeout(pollTimer);
  pollTimer = setTimeout(pollJob, 850);
}

async function pollJob() {
  if (!currentJobId) return;
  try {
    const response = await fetch(`/api/automation/jobs/${currentJobId}`, { credentials: 'same-origin' });
    if (!response.ok) throw new Error();
    const job = await response.json();
    renderJob(job);
    if (['Completed', 'Failed', 'Cancelled'].includes(job.state)) {
      currentJobId = null;
      setBusy(false);
      cancelButton.hidden = true;
      cancelButton.disabled = false;
      return;
    }
    schedulePoll();
  } catch {
    showError('İş durumu alınamadı. Bağlantıyı kontrol edin.');
    schedulePoll();
  }
}

function renderJob(job) {
  const labels = {
    Queued: ['Sırada', 'İş sıraya alındı.', 'running'],
    Running: ['Çalışıyor', 'Canias otomasyonu devam ediyor.', 'running'],
    Completed: ['Tamamlandı', 'Plan kopyalama tamamlandı.', 'success'],
    Failed: ['Başarısız', 'İşlem tamamlanamadı.', 'failed'],
    Cancelled: ['İptal edildi', 'Otomasyon durduruldu.', 'failed']
  };
  const [label, title, dotClass] = labels[job.state] || labels.Queued;
  statusLabel.textContent = label;
  statusTitle.textContent = title;
  statusMessage.textContent = job.message;
  statusDot.className = `status-dot ${dotClass}`;
  const total = Math.max(0, job.totalCopies);
  const completed = Math.min(job.completedCopies, total);
  progressBar.style.width = total ? `${(completed / total) * 100}%` : '0%';
  progressText.textContent = `${completed} / ${total}`;
}

function setBusy(busy) {
  startButton.disabled = busy;
  startButton.querySelector('span').textContent = busy ? 'Otomasyon çalışıyor…' : 'Otomasyonu başlat';
}

function showError(message) {
  formError.textContent = message;
  formError.hidden = false;
}

function hideError() {
  formError.hidden = true;
  formError.textContent = '';
}

loadProfile();

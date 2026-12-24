import { Component, EventEmitter, Input, OnDestroy, OnInit, Output, computed, inject, signal } from '@angular/core';
import { ApiService } from '../core/api.service';
import { AuthService, AuthUser } from '../core/auth.service';
import { VoiceService } from '../core/voice.service';
import { EnableAiWizardComponent } from '../shared/enable-ai-wizard.component';

type Page = 'dashboard' | 'workflows' | 'agents' | 'customers' | 'operations' | 'reports' | 'settings' | 'help';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [EnableAiWizardComponent],
  templateUrl: './dashboard.component.html'
})
export class DashboardComponent implements OnInit, OnDestroy {
  @Input({ required: true }) user!: AuthUser;
  @Output() signedOut = new EventEmitter<void>();

  api = inject(ApiService);
  auth = inject(AuthService);
  voice = inject(VoiceService);

  page = signal<Page>('dashboard');
  sideOpen = signal(false);
  notesOpen = signal(false);
  search = signal('');
  toast = signal('');
  busy = signal(false);
  pageError = signal('');
  private toastTimer: any = null;

  // Data signals
  dash = signal<any | null>(null);
  days = signal(30);
  workflows = signal<any[]>([]);
  agents = signal<any[]>([]);
  agentDetail = signal<any | null>(null);
  customers = signal<any[]>([]);
  cases = signal<any[]>([]);
  caseFilter = signal('');
  caseDetail = signal<any | null>(null);
  approvals = signal<any[]>([]);
  reports = signal<any | null>(null);
  settings = signal<any | null>(null);
  audit = signal<any | null>(null);
  kbs = signal<any[]>([]);
  voiceStatus = signal<{ sttConfigured: boolean; ttsConfigured: boolean } | null>(null);

  // Chat
  messages = signal<{ who: 'me' | 'bot' | 'err'; text: string; agentId?: string | null; agentName?: string }[]>([]);
  chatInput = signal('');
  chatAgent = signal('');
  conversationId = signal<string | null>(null);
  sending = signal(false);
  voiceEnabled = signal(true);
  lastBotReply = signal<{ text: string; agentId: string | null } | null>(null);
  enableAiOpen = signal(false);
  localAiStatus = signal<{ connected: boolean; installed: boolean; activated: boolean }>({ connected: false, installed: false, activated: false });
  sendElapsed = signal(0);
  private sendTimer: any = null;

  // Forms
  newCase = signal<{ workflowCode: string; customerId: string; inputs: string }>({ workflowCode: 'WF-01', customerId: '', inputs: '{}' });
  manualNote = signal('');
  assignTarget = signal('');
  custForm = signal<{ id: number | null; name: string; email: string; phone: string; city: string; country: string; status: string; notes: string }>({
    id: null, name: '', email: '', phone: '', city: '', country: '', status: 'Active', notes: ''
  });
  showCustForm = signal(false);
  custQuery = signal('');
  agentEdit = signal<{ systemInstructions: string; thinking: boolean; active: boolean; voice: boolean; temperature: number; maxTokens: number }>({
    systemInstructions: '', thinking: false, active: true, voice: true, temperature: 0.3, maxTokens: 1024
  });
  expandedWf = signal<string | null>(null);
  newKbName = signal('');
  newDoc = signal<{ knowledgeBaseId: number; title: string; content: string }>({ knowledgeBaseId: 0, title: '', content: '' });
  pwForm = signal({ current: '', next: '' });
  expandedCase = signal<string | null>(null);

  filteredWorkflows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const list = this.dash()?.workflows ?? [];
    return q ? list.filter((w: any) => (w.id + ' ' + w.name + ' ' + w.description).toLowerCase().includes(q)) : list;
  });
  agentStatusFilter = signal('All');
  filteredAgents = computed(() => {
    const q = this.search().trim().toLowerCase();
    const list = this.dash()?.agents ?? [];
    return q ? list.filter((a: any) => (a.agentId + ' ' + a.name + ' ' + a.roleTitle).toLowerCase().includes(q)) : list;
  });
  dashboardAgents = computed(() => {
    const st = this.agentStatusFilter();
    const list = this.filteredAgents().filter((a: any) => st === 'All' || this.agentState(a) === st);
    return list.slice(0, 4);
  });
  pendingApprovals = computed(() => this.dash()?.pendingApprovals ?? []);
  userRoles = computed(() => this.auth.user()?.roles ?? []);

  ngOnInit() {
    this.loadDashboard();
    this.loadAgents();
    this.loadWorkflows();
    this.loadApprovals();
    if (this.auth.can('voice.use')) {
      this.api.get<{ sttConfigured: boolean; ttsConfigured: boolean }>('/api/voice/status')
        .then(s => { this.voiceStatus.set(s); this.voice.setServerConfig(s.sttConfigured, s.ttsConfigured); })
        .catch(() => this.voice.setServerConfig(false, false));
    }
    this.messages.set([{ who: 'bot', text: `Hello ${this.user.displayName}! Ask me about workflows, agents, customers or reports. I answer from live system data.` }]);
  }

  ngOnDestroy() {
    this.voice.stopSpeaking();
    this.voice.cancelRecording();
    if (this.toastTimer) clearTimeout(this.toastTimer);
    if (this.sendTimer) clearInterval(this.sendTimer);
  }

  notify(msg: string) {
    this.toast.set(msg);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(''), 3500);
  }

  fail(e: any) {
    this.pageError.set(e?.message || 'The request failed.');
    this.notify(e?.message || 'The request failed.');
  }

  clearError() { this.pageError.set(''); }

  signOut() {
    this.voice.stopSpeaking();
    this.api.post('/api/auth/logout').catch(() => {});
    this.signedOut.emit();
  }

  can(perm: string) { return this.auth.can(perm); }

  // ---------- navigation ----------
  nav(p: Page) {
    this.page.set(p);
    this.sideOpen.set(false);
    this.notesOpen.set(false);
    this.pageError.set('');
    if (p === 'dashboard') this.loadDashboard();
    if (p === 'workflows') this.loadWorkflows();
    if (p === 'agents') this.loadAgents();
    if (p === 'customers') this.loadCustomers();
    if (p === 'operations') { this.loadCases(); this.loadApprovals(); this.loadCustomers(); }
    if (p === 'reports') this.loadReports();
    if (p === 'settings') { this.loadSettings(); this.loadKnowledge(); if (this.can('audit.view')) this.loadAudit(); }
    window.scrollTo(0, 0);
  }

  // ---------- loaders ----------
  async loadDashboard() {
    if (!this.can('dashboard.view')) return;
    try { this.dash.set(await this.api.get('/api/dashboard?days=' + this.days())); } catch (e) { this.fail(e); }
  }
  async changeDays(e: Event) {
    this.days.set(Number((e.target as HTMLSelectElement).value));
    await this.loadDashboard();
  }
  async loadWorkflows() {
    if (!this.can('workflows.view')) return;
    try { this.workflows.set(await this.api.get('/api/workflows')); } catch (e) { this.fail(e); }
  }
  async loadAgents() {
    if (!this.can('agents.view')) return;
    try { this.agents.set(await this.api.get('/api/agents')); } catch (e) { this.fail(e); }
  }
  async loadApprovals() {
    if (!this.can('workflows.view')) return;
    try { this.approvals.set(await this.api.get('/api/approvals/pending')); } catch (e) { this.fail(e); }
  }
  async loadCustomers() {
    if (!this.can('customers.view')) return;
    try {
      const q = this.custQuery().trim();
      this.customers.set(await this.api.get('/api/customers' + (q ? '?q=' + encodeURIComponent(q) : '')));
    } catch (e) { this.fail(e); }
  }
  async loadCases() {
    if (!this.can('workflows.view')) return;
    try {
      const st = this.caseFilter();
      this.cases.set(await this.api.get('/api/cases' + (st ? '?status=' + encodeURIComponent(st) : '')));
    } catch (e) { this.fail(e); }
  }
  async loadReports() {
    if (!this.can('reports.view')) return;
    try { this.reports.set(await this.api.get('/api/reports/summary')); } catch (e) { this.fail(e); }
  }
  async loadSettings() {
    if (!this.can('settings.view')) return;
    try { this.settings.set(await this.api.get('/api/settings')); } catch (e) { this.fail(e); }
  }
  async loadAudit() {
    try { this.audit.set(await this.api.get('/api/reports/audit?take=100')); } catch (e) { this.fail(e); }
  }
  async loadKnowledge() {
    try { this.kbs.set(await this.api.get('/api/knowledge')); } catch (e) { this.fail(e); }
  }

  // ---------- workflows & cases ----------
  async openWorkflowCases(code: string) {
    this.caseFilter.set('');
    this.nav('operations');
    await this.loadCases();
    this.caseFilter.set(code);
    this.newCase.update(f => ({ ...f, workflowCode: code }));
  }

  agentState(a: any): string {
    return !a.isActive ? 'Inactive' : (a.busy ? 'Working' : 'Online');
  }

  setAgentStatusFilter(e: Event) {
    this.agentStatusFilter.set((e.target as HTMLSelectElement).value);
  }

  toggleWfSteps(code: string) {
    this.expandedWf.update(cur => cur === code ? null : code);
  }

  setNewCaseField(field: 'workflowCode' | 'customerId' | 'inputs', e: Event) {
    const v = (e.target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
    this.newCase.update(f => ({ ...f, [field]: v }));
  }

  async startCase() {
    this.pageError.set('');
    const f = this.newCase();
    let parsed: any;
    try {
      parsed = JSON.parse(f.inputs || '{}');
    } catch {
      this.pageError.set('Case data must be valid JSON, for example {"enquiry": "..."}.');
      return;
    }
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      this.pageError.set('Case data must be a JSON object, for example {"enquiry": "..."}.'); return;
    }
    this.busy.set(true);
    try {
      const body: any = { workflowCode: f.workflowCode, inputsJson: JSON.stringify(parsed) };
      if (f.customerId) body.customerId = Number(f.customerId);
      const created = await this.api.post<any>('/api/cases', body);
      this.caseDetail.set(created);
      this.manualNote.set('');
      this.assignTarget.set('');
      this.notify('Case ' + created.caseNumber + ' started.');
      await Promise.all([this.loadCases(), this.loadApprovals(), this.loadDashboard()]);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  async openCase(id: string) {
    this.pageError.set('');
    try {
      const d = await this.api.get<any>('/api/cases/' + id);
      this.caseDetail.set(d);
      this.manualNote.set('');
      this.assignTarget.set('');
      if (this.page() !== 'operations') this.nav('operations');
    } catch (e) { this.fail(e); }
  }

  setManualNote(e: Event) { this.manualNote.set((e.target as HTMLTextAreaElement).value); }
  setAssignTarget(e: Event) { this.assignTarget.set((e.target as HTMLSelectElement).value); }

  async completeManual() {
    const detail = this.caseDetail();
    if (!detail) return;
    if (!this.manualNote().trim()) { this.pageError.set('Add a note for this step first.'); return; }
    this.busy.set(true); this.pageError.set('');
    try {
      const updated = await this.api.post<any>(`/api/cases/${detail.id}/manual`, { note: this.manualNote() });
      this.caseDetail.set(updated);
      this.manualNote.set('');
      this.notify('Manual step saved. Evidence recorded.');
      await Promise.all([this.loadCases(), this.loadApprovals(), this.loadDashboard()]);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  async cancelCase() {
    const detail = this.caseDetail();
    if (!detail) return;
    if (!window.confirm('Cancel case ' + detail.caseNumber + '? Open steps will close.')) return;
    this.busy.set(true);
    try {
      const updated = await this.api.post<any>(`/api/cases/${detail.id}/cancel`, {});
      this.caseDetail.set(updated);
      this.notify('Case cancelled.');
      await Promise.all([this.loadCases(), this.loadApprovals(), this.loadDashboard()]);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  async assignCurrentTask() {
    const detail = this.caseDetail();
    if (!detail || !this.assignTarget()) { this.pageError.set('Choose a person or agent to assign.'); return; }
    const task = (detail.tasks || []).find((t: any) => t.status === 'WaitingManual' || t.status === 'Pending' || t.status === 'InProgress');
    if (!task) { this.pageError.set('No open task to assign.'); return; }
    this.busy.set(true);
    try {
      const val = this.assignTarget();
      const body = val.startsWith('AG-') ? { agentId: val, notes: 'Assigned from case view' } : { assigneeUserId: val, notes: 'Assigned from case view' };
      await this.api.post(`/api/cases/tasks/${task.id}/assign`, body);
      this.notify('Task assigned.');
      await this.openCase(detail.id);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  async decide(item: { id: string; title: string }, decision: 'Approved' | 'Rejected') {
    const comment = window.prompt(decision === 'Rejected' ? 'Reason for rejection (required):' : 'Comment (optional):', '');
    if (comment === null) return;
    if (decision === 'Rejected' && !comment.trim()) { this.pageError.set('Add a short reason to reject.'); return; }
    this.busy.set(true); this.pageError.set('');
    try {
      await this.api.post(`/api/approvals/${item.id}/decision`, { decision, comment });
      this.notify(`Approval ${decision.toLowerCase()}.`);
      await Promise.all([this.loadApprovals(), this.loadDashboard(), this.loadCases()]);
      const detail = this.caseDetail();
      if (detail) await this.openCase(detail.id);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  async approveFromCase(a: { id: string; title: string }, decision: 'Approved' | 'Rejected') {
    await this.decide(a, decision);
  }

  caseKindLabel(kind: string): string {
    return kind === 'approval' ? 'Approval gate' : kind === 'manual' ? 'Manual step' : kind === 'fee' ? 'Fee calculation' : 'Agent step';
  }

  statusLabel(status: string | null | undefined): string {
    switch (status) {
      case 'InProgress': return 'In Progress';
      case 'WaitingApproval': return 'Waiting Approval';
      case 'WaitingManual': return 'Waiting Manual';
      case 'Completed': return 'Completed';
      case 'Rejected': return 'Rejected';
      case 'Cancelled': return 'Cancelled';
      case 'Failed': return 'Failed';
      default: return status || 'Pending';
    }
  }

  statusClass(status: string | null | undefined): string {
    if (!status) return 'off';
    if (status === 'Completed') return '';
    if (status === 'InProgress') return '';
    if (status === 'WaitingApproval') return 'wait';
    if (status === 'WaitingManual') return 'wait';
    if (status === 'Failed' || status === 'Rejected') return 'bad';
    return 'off';
  }

  exportCase() {
    const detail = this.caseDetail();
    if (!detail) return;
    const url = URL.createObjectURL(new Blob([JSON.stringify(detail, null, 2)], { type: 'application/json' }));
    const a = document.createElement('a');
    a.href = url; a.download = `${detail.caseNumber}.json`; a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  // ---------- customers ----------
  setCustQuery(e: Event) {
    this.custQuery.set((e.target as HTMLInputElement).value);
    this.loadCustomers();
  }
  newCustomer() {
    this.custForm.set({ id: null, name: '', email: '', phone: '', city: '', country: '', status: 'Active', notes: '' });
    this.showCustForm.set(true);
  }
  editCustomer(c: any) {
    this.custForm.set({ id: c.id, name: c.name, email: c.email || '', phone: c.phone || '', city: c.city || '', country: c.country || '', status: c.status, notes: c.notes || '' });
    this.showCustForm.set(true);
  }
  setCustField(field: string, e: Event) {
    const v = (e.target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
    this.custForm.update(f => ({ ...f, [field]: v }));
  }
  cancelCustForm() { this.showCustForm.set(false); this.custForm.update(f => ({ ...f, id: null })); }
  async saveCustomer() {
    this.busy.set(true); this.pageError.set('');
    const f = this.custForm();
    try {
      if (f.id) await this.api.put('/api/customers/' + f.id, f);
      else await this.api.post('/api/customers', f);
      this.showCustForm.set(false);
      this.notify(f.id ? 'Customer updated.' : 'Customer created.');
      await this.loadCustomers();
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }
  async deleteCustomer(c: any) {
    if (!window.confirm(`Remove customer "${c.name}"? Customers with cases are marked Inactive.`)) return;
    this.busy.set(true);
    try {
      const res = await this.api.del<any>('/api/customers/' + c.id);
      this.notify(res?.message || 'Customer removed.');
      await this.loadCustomers();
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  // ---------- agents ----------
  async openAgent(agentId: string) {
    this.pageError.set('');
    try {
      const a = await this.api.get<any>('/api/agents/' + agentId);
      this.agentDetail.set(a);
      this.agentEdit.set({
        systemInstructions: a.systemInstructions || '',
        thinking: !!a.thinkingEnabled,
        active: !!a.isActive,
        voice: !!a.voiceEnabled,
        temperature: a.modelConfiguration?.temperature ?? 0.3,
        maxTokens: a.modelConfiguration?.maxTokens ?? 1024
      });
      if (this.page() !== 'agents') this.nav('agents');
    } catch (e) { this.fail(e); }
  }
  closeAgent() { this.agentDetail.set(null); }
  setAgentField(field: string, e: Event) {
    const el = e.target as HTMLInputElement | HTMLTextAreaElement;
    const v: any = el.type === 'checkbox' ? (el as HTMLInputElement).checked : (el.type === 'number' ? Number(el.value) : el.value);
    this.agentEdit.update(f => ({ ...f, [field]: v }));
  }
  async saveAgent() {
    const a = this.agentDetail();
    if (!a) return;
    this.busy.set(true); this.pageError.set('');
    try {
      const f = this.agentEdit();
      await this.api.put('/api/agents/' + a.agentId, {
        systemInstructions: f.systemInstructions, isActive: f.active, thinkingEnabled: f.thinking,
        voiceEnabled: f.voice, temperature: f.temperature, maxTokens: f.maxTokens
      });
      this.notify('Agent ' + a.agentId + ' saved.');
      await Promise.all([this.openAgent(a.agentId), this.loadAgents()]);
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  // ---------- assistant & voice ----------
  setChatInput(e: Event) { this.chatInput.set((e.target as HTMLInputElement).value); }
  setChatAgent(e: Event) { this.chatAgent.set((e.target as HTMLSelectElement).value); }
  agentName(agentId: string | null | undefined): string {
    if (!agentId) return '';
    const a = this.agents().find((x: any) => x.agentId === agentId);
    return a?.name || '';
  }

  async sendMessage(text?: string) {
    if (!this.can('assistant.use')) { this.pageError.set('Your role cannot use the assistant.'); return; }
    const msg = (text ?? this.chatInput()).trim();
    if (!msg || this.sending()) return;
    this.messages.update(m => [...m, { who: 'me', text: msg }]);
    this.chatInput.set('');
    this.sending.set(true);
    this.sendElapsed.set(0);
    if (this.sendTimer) clearInterval(this.sendTimer);
    this.sendTimer = setInterval(() => this.sendElapsed.update(n => n + 1), 1000);
    try {
      const res = await this.api.post<any>('/api/assistant/chat', {
        message: msg, agentId: this.chatAgent() || null, conversationId: this.conversationId()
      });
      this.conversationId.set(res.conversationId);
      const aid = res.agentId || null;
      this.messages.update(m => [...m, { who: 'bot', text: res.reply, agentId: aid, agentName: this.agentName(aid) }]);
      this.lastBotReply.set({ text: res.reply, agentId: aid });
      if (this.voiceEnabled() && this.voice.ttsAvailable && (this.can('voice.use') || this.can('voice.output'))) {
        this.voice.speak(res.reply, aid, aid || this.chatAgent() || null).catch(() => {});
      }
    } catch (e: any) {
      this.messages.update(m => [...m, { who: 'err', text: e?.message || 'The assistant could not answer.' }]);
    } finally {
      if (this.sendTimer) { clearInterval(this.sendTimer); this.sendTimer = null; }
      this.sending.set(false);
    }
  }

  async toggleMic() {
    if (!this.can('voice.use') && !this.can('voice.input')) { this.pageError.set('Your role does not have permission for voice input (voice.input / voice.use).'); return; }
    if (!this.voiceEnabled()) { this.notify('AI Voice is disabled. Enable AI Voice to use the microphone.'); return; }
    const st = this.voice.status();
    if (st === 'recording') {
      this.pageError.set('');
      if (this.voice.usesBrowserStt()) {
        try {
          const heard = await this.voice.stopBrowserRecording();
          if (heard) await this.sendMessage(heard);
          else this.notify('No speech was detected. Try again.');
        } catch (e: any) {
          this.fail(e);
        }
        return;
      }
      try {
        const res = await this.voice.stopAndAsk(this.chatAgent() || null, this.conversationId());
        if (res.heard) this.messages.update(m => [...m, { who: 'me', text: res.heard }]);
        if (res.message) this.messages.update(m => [...m, { who: 'err', text: res.message as string }]);
        if (res.reply) {
          this.conversationId.set(res.conversationId);
          const aid = res.agentId || null;
          this.messages.update(m => [...m, { who: 'bot', text: res.reply, agentId: aid, agentName: this.agentName(aid) }]);
          this.lastBotReply.set({ text: res.reply, agentId: aid });
          if (this.voiceEnabled() && this.voice.ttsAvailable && (this.can('voice.use') || this.can('voice.output'))) await this.voice.speak(res.reply, aid, aid || this.chatAgent() || null).catch((e: any) => this.notify(e?.message || 'Speech output failed.'));
        }
      } catch (e: any) {
        this.fail(e);
      }
      return;
    }
    if (st === 'speaking') { this.voice.stopSpeaking(); this.notify('Stopped speaking.'); return; }
    if (st === 'transcribing') return;
    try {
      await this.voice.startRecording();
    } catch (e: any) {
      this.pageError.set(e?.message || 'Microphone access failed.');
      this.notify(e?.message || 'Microphone access failed.');
    }
  }

  stopSpeaking() { this.voice.stopSpeaking(); this.notify('Stopped speaking.'); }

  toggleVoiceEnabled() {
    const next = !this.voiceEnabled();
    this.voiceEnabled.set(next);
    if (!next) this.voice.stopSpeaking();
    this.notify(next ? 'AI Voice enabled.' : 'AI Voice disabled (text only).');
  }

  replayLastReply() {
    const last = this.lastBotReply();
    if (!last) return;
    if (!this.can('voice.use') && !this.can('voice.output')) { this.pageError.set('Your role does not have permission for voice output (voice.output / voice.use).'); return; }
    if (!this.voice.ttsAvailable) { this.notify('This browser does not support spoken replies.'); return; }
    this.voice.speak(last.text, last.agentId, last.agentId || this.chatAgent() || null).catch((e: any) => this.notify(e?.message || 'Speech output failed.'));
  }

  // ---------- knowledge ----------
  setNewKbName(e: Event) { this.newKbName.set((e.target as HTMLInputElement).value); }
  setNewDocField(field: string, e: Event) {
    const el = e.target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;
    const v: any = field === 'knowledgeBaseId' ? Number(el.value) : el.value;
    this.newDoc.update(d => ({ ...d, [field]: v }));
  }
  async createKb() {
    if (!this.newKbName().trim()) return;
    try {
      await this.api.post('/api/knowledge/bases', { name: this.newKbName() });
      this.newKbName.set('');
      this.notify('Knowledge base created.');
      await this.loadKnowledge();
    } catch (e) { this.fail(e); }
  }
  async addDoc() {
    this.busy.set(true);
    try {
      await this.api.post('/api/knowledge/documents', this.newDoc());
      this.newDoc.set({ knowledgeBaseId: this.newDoc().knowledgeBaseId, title: '', content: '' });
      this.notify('Document added and chunked.');
      await this.loadKnowledge();
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }
  async deleteDoc(d: any) {
    if (!window.confirm(`Delete document "${d.title}"?`)) return;
    try { await this.api.del('/api/knowledge/documents/' + d.id); this.notify('Document deleted.'); await this.loadKnowledge(); } catch (e) { this.fail(e); }
  }

  // ---------- settings ----------
  setPwField(field: 'current' | 'next', e: Event) { this.pwForm.update(f => ({ ...f, [field]: (e.target as HTMLInputElement).value })); }
  async changePassword() {
    this.busy.set(true);
    try {
      await this.api.post('/api/auth/change-password', { currentPassword: this.pwForm().current, newPassword: this.pwForm().next });
      this.pwForm.set({ current: '', next: '' });
      this.notify('Password changed.');
    } catch (e) { this.fail(e); } finally { this.busy.set(false); }
  }

  toggleExpandedCase(id: string) { this.expandedCase.update(c => c === id ? null : id); }

  // ---------- display helpers ----------
  wfColor(i: number): string {
    return ['#2563eb', '#7c3aed', '#16a36a', '#f59e0b', '#0891b2', '#0d9488', '#dc2626'][i % 7];
  }
  agColor(i: number): string {
    return ['#2563eb', '#0d9488', '#7c3aed', '#d97706', '#0891b2', '#16a36a'][i % 6];
  }
  initials(name: string): string {
    return (name || '?').split(/\s+/).map(w => w[0]).join('').slice(0, 2).toUpperCase();
  }
  fmtAgo(iso: string | null | undefined): string {
    if (!iso) return '';
    const d = new Date(iso.endsWith('Z') || iso.includes('+') ? iso : iso + 'Z');
    const diff = Math.max(0, Date.now() - d.getTime()) / 1000;
    if (diff < 60) return 'just now';
    if (diff < 3600) return Math.floor(diff / 60) + ' mins ago';
    if (diff < 86400) return Math.floor(diff / 3600) + ' hours ago';
    return Math.floor(diff / 86400) + ' days ago';
  }
  fmtDate(iso: string | null | undefined): string {
    if (!iso) return '—';
    const d = new Date(iso.endsWith('Z') || iso.includes('+') ? iso : iso + 'Z');
    return d.toLocaleString();
  }
  pretty(s: string | null | undefined): string {
    if (!s) return '';
    try { return JSON.stringify(JSON.parse(s), null, 2); } catch { return s; }
  }
  actionLabel(action: string): string {
    const map: Record<string, string> = {
      'workflow.start': 'Workflow case started', 'workflow.complete': 'Workflow case completed', 'workflow.failed': 'Workflow step failed',
      'workflow.cancel': 'Workflow case cancelled', 'approval.approved': 'Approval gate approved', 'approval.rejected': 'Approval gate rejected',
      'manual.complete': 'Manual step completed', 'task.assign': 'Task assigned', 'customer.create': 'Customer created',
      'customer.update': 'Customer updated', 'customer.delete': 'Customer deleted', 'customer.deactivate': 'Customer deactivated',
      'agent.update': 'Agent settings changed', 'auth.login': 'User signed in', 'assistant.chat': 'Assistant message', 'voice.transcribe': 'Voice transcript'
    };
    return map[action] || action;
  }

  // Analytics chart helpers
  chart(d: any) {
    const W = 520, H = 230, L = 36, R = 12, T = 14, B = 30;
    const labels: string[] = d?.labels ?? [];
    const values: number[] = d?.values ?? [];
    const max = Math.max(10, ...values) * 1.15;
    const n = Math.max(1, values.length);
    const x = (i: number) => L + (W - L - R) * (n === 1 ? 0.5 : i / (n - 1));
    const y = (v: number) => T + (H - T - B) * (1 - v / max);
    const grid: { y: number; label: number }[] = [];
    for (let i = 0; i <= 4; i++) grid.push({ y: y(max * i / 4), label: Math.round(max * i / 4) });
    const pts = values.map((v, i) => `${x(i).toFixed(1)},${y(v).toFixed(1)}`);
    const area = values.length ? `M${x(0).toFixed(1)},${y(0)} L${pts.join(' L')} L${x(n - 1).toFixed(1)},${y(0)} Z` : '';
    const dots = values.map((v, i) => ({ cx: x(i), cy: y(v) }));
    const xLabels = labels.map((lb, i) => ({ x: x(i), label: lb, anchor: i === 0 ? 'start' : (i === n - 1 ? 'end' : 'middle') }));
    return { W, H, L, R, T, B, grid, pts: pts.join(' '), area, dots, xLabels: xLabels.length ? xLabels : [] };
  }

  donut(s: any) {
    const r = 54; const c = 2 * Math.PI * r;
    const total = Math.max(1, (s?.completed ?? 0) + (s?.inProgress ?? 0) + (s?.pending ?? 0));
    const done = c * (s?.completed ?? 0) / total;
    const prog = c * (s?.inProgress ?? 0) / total;
    return { c, done, prog, doneOffset: 0, progOffset: -done };
  }
}

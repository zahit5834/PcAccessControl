import SwiftUI

struct ScheduleRulesView: View {
    @EnvironmentObject private var vm: ControlViewModel
    @State private var draftRules: [ScheduleRuleDto] = []
    @State private var isSaving = false

    var body: some View {
        NavigationStack {
            List {
                ForEach($draftRules) { $rule in
                    Section(rule.turkishDayName) {
                        Toggle("Oyun Kullanıcısı İzinli", isOn: $rule.isAllowed)

                        if rule.isAllowed {
                            Stepper("Günlük Kota: \(rule.dailyLimitMinutes) dk",
                                    value: $rule.dailyLimitMinutes, in: 15...720, step: 15)

                            HStack {
                                Text("Saat Aralığı")
                                Spacer()
                                TextField("09:00", text: $rule.allowedStartTime)
                                    .frame(width: 65)
                                    .multilineTextAlignment(.center)
                                    .textFieldStyle(.roundedBorder)
                                Text("-")
                                TextField("22:00", text: $rule.allowedEndTime)
                                    .frame(width: 65)
                                    .multilineTextAlignment(.center)
                                    .textFieldStyle(.roundedBorder)
                            }

                            Toggle("Girişte Mobil Onay İste", isOn: $rule.requireApprovalOnLogin)
                        }
                    }
                }
            }
            .navigationTitle("Haftalık Kurallar")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button {
                        Task {
                            isSaving = true
                            await vm.saveRules(draftRules)
                            isSaving = false
                        }
                    } label: {
                        if isSaving { ProgressView() } else { Text("Kaydet").bold() }
                    }
                    .disabled(isSaving || draftRules.isEmpty)
                }
            }
            .onAppear {
                draftRules = orderedRules(vm.rules)
            }
            .onChange(of: vm.rules.count) { _ in
                draftRules = orderedRules(vm.rules)
            }
        }
    }

    private func orderedRules(_ source: [ScheduleRuleDto]) -> [ScheduleRuleDto] {
        // Order Monday(1)...Saturday(6), Sunday(0)
        source.sorted {
            let a = $0.dayOfWeek == 0 ? 7 : $0.dayOfWeek
            let b = $1.dayOfWeek == 0 ? 7 : $1.dayOfWeek
            return a < b
        }
    }
}

require 'yaml'
require 'json'
def read_model(path)
  YAML.safe_load(File.read(path).lines.drop(3).join)['MonoBehaviour']
end
guids=[]
Dir.glob("output/*/Unity").sort.each do |folder|
  base=File.dirname(folder)
  src=JSON.parse(File.read(base+'/blocks.json'))
  info=JSON.parse(File.read(base+'/anatomy.json'))
  mat=read_model(folder+'/Palette.asset')['materials'].map{|m|m['id']}
  Dir.glob(folder+'/*.meta').each{|meta|guids << YAML.safe_load(File.read(meta))['guid']}
  guid=YAML.safe_load(File.read(folder+'/Palette.asset.meta'))['guid']
  [File.basename(base), File.basename(base)+'Inside'].each do |name|
    data=read_model(folder+'/'+name+'.asset')
    expected=name.end_with?('Inside') ? src.select{|b| b[6]>1} : src
    raise unless data['blocks'].size==expected.size && data['parts'].size==14
    raise unless data['motions'].size==5 && data['attachments'][0]['mounted']['fileID']==0
    raise unless data['library']['guid']==guid
    data['parts'].each{|p|raise unless p['pivot'].values.map{|n|n*16}==info['pivot'][p['id']]}
    data['blocks'].each_with_index do |b,i|
      v=b['min'].values.map{|n|n*16}+[16/b['divisions'],b['materialId'],b['partId']]
      raise unless v==expected[i][0..5] && mat.include?(v[4])
    end
    puts "#{name} OK #{expected.size}"
  end
end
raise unless guids.uniq.size==guids.size
